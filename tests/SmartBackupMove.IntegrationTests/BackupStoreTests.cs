using System.Diagnostics;
using System.Text;
using System.Text.Json;
using SmartBackupMove.Infrastructure.FileSystem;
using SmartBackupMove.Infrastructure.Storage;
using SmartBackupMove.Infrastructure.Persistence;
using SmartBackupMove.Infrastructure.Windows;

namespace SmartBackupMove.IntegrationTests;

public class BackupStoreTests
{
    [Fact]
    public void SessionCannotBeConstructedWithoutValidatedWriterLock() => Assert.Empty(typeof(BackupStoreSession).GetConstructors());

    [Fact]
    public async Task NewStore_OwnerContractMatchesScanner_AndReopensSameStore()
    {
        using var workspace = new TemporaryWorkspace();
        var destination = WindowsFixture.CreateRoot(workspace, "destination");
        Guid id;
        using (var session = await BackupStoreSession.OpenForBackupAsync(destination, CancellationToken.None))
        {
            id = session.Owner.StoreId;
            Assert.NotEqual(Guid.Empty, id);
            Assert.Equal(1, session.Owner.SchemaVersion);
            Assert.Equal(TimeSpan.Zero, session.Owner.CreatedUtc.Offset);
            Assert.False(string.IsNullOrWhiteSpace(session.Owner.MachineName));
            using var json = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(session.StorePath, "owner.json")));
            Assert.Equal(id, json.RootElement.GetProperty("StoreId").GetGuid());
            Assert.Equal(1, json.RootElement.GetProperty("SchemaVersion").GetInt32());
        }
        var scan = await new FileScanner().ScanAsync(destination, CancellationToken.None);
        Assert.True(scan.IsComplete);
        Assert.Empty(scan.Files);
        Assert.Empty(scan.Warnings);
        Assert.Contains(scan.Exclusions, x => x.Contains("owner.json hợp lệ", StringComparison.Ordinal));
        using var reopened = await BackupStoreSession.OpenForBackupAsync(destination, CancellationToken.None);
        Assert.Equal(id, reopened.Owner.StoreId);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("{\"StoreId\":\"00000000-0000-0000-0000-000000000000\",\"SchemaVersion\":1,\"CreatedUtc\":\"2026-12-12T00:00:00Z\",\"MachineName\":\"PC\"}")]
    [InlineData("{\"StoreId\":\"11111111-1111-1111-1111-111111111111\",\"SchemaVersion\":2,\"CreatedUtc\":\"2026-12-12T00:00:00Z\",\"MachineName\":\"PC\"}")]
    [InlineData("{\"StoreId\":\"11111111-1111-1111-1111-111111111111\",\"SchemaVersion\":1,\"CreatedUtc\":\"2026-12-12T00:00:00+07:00\",\"MachineName\":\"PC\"}")]
    public async Task UnknownStore_IsRejectedWithoutChangingAnyFiles(string? marker)
    {
        using var workspace = new TemporaryWorkspace();
        var destination = WindowsFixture.CreateRoot(workspace, "destination");
        var store = Path.Combine(destination, ".smartbackup");
        Directory.CreateDirectory(store);
        await File.WriteAllTextAsync(Path.Combine(store, "user-data.txt"), "keep");
        if (marker is not null) await File.WriteAllTextAsync(Path.Combine(store, "owner.json"), marker);
        var before = Capture(store);
        await Assert.ThrowsAsync<IOException>(() => BackupStoreSession.OpenForBackupAsync(destination, CancellationToken.None));
        Assert.Equal(before, Capture(store));
        Assert.False(File.Exists(Path.Combine(store, "writer.lock")));
    }

    [Fact]
    public async Task SecondWriter_IsRejectedUntilFirstSessionCloses()
    {
        using var workspace = new TemporaryWorkspace();
        var destination = WindowsFixture.CreateRoot(workspace, "destination");
        using (var first = await BackupStoreSession.OpenForBackupAsync(destination, CancellationToken.None))
        {
            var error = await Assert.ThrowsAsync<IOException>(() => BackupStoreSession.OpenForBackupAsync(destination, CancellationToken.None));
            Assert.Contains("writer", error.Message, StringComparison.OrdinalIgnoreCase);
        }
        using var next = await BackupStoreSession.OpenForBackupAsync(destination, CancellationToken.None);
        Assert.NotEqual(Guid.Empty, next.Owner.StoreId);
    }

    [Fact]
    public async Task WriterLock_ExcludesAnotherProcess()
    {
        using var workspace = new TemporaryWorkspace();
        var destination = WindowsFixture.CreateRoot(workspace, "destination");
        using var session = await BackupStoreSession.OpenForBackupAsync(destination, CancellationToken.None);
        var path = Path.Combine(session.StorePath, "writer.lock").Replace("'", "''");
        var script = "$ErrorActionPreference='Stop';try{$s=[IO.File]::Open('" + path + "',[IO.FileMode]::Open,[IO.FileAccess]::ReadWrite,[IO.FileShare]::None);$s.Dispose();exit 9}catch [IO.IOException]{exit 0}";
        var start = new ProcessStartInfo("powershell.exe") { UseShellExecute = false, CreateNoWindow = true };
        start.ArgumentList.Add("-NoProfile"); start.ArgumentList.Add("-NonInteractive"); start.ArgumentList.Add("-EncodedCommand");
        start.ArgumentList.Add(Convert.ToBase64String(Encoding.Unicode.GetBytes(script)));
        using var process = Process.Start(start)!;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await process.WaitForExitAsync(timeout.Token);
        Assert.Equal(0, process.ExitCode);
    }

    [JunctionFact]
    public async Task StoreJunction_IsRejectedWithoutWritingTarget()
    {
        using var workspace = new TemporaryWorkspace();
        var destination = WindowsFixture.CreateRoot(workspace, "destination");
        var other = WindowsFixture.CreateRoot(workspace, "other");
        var store = Path.Combine(destination, ".smartbackup");
        WindowsFixture.CreateJunction(store, other);
        try
        {
            await Assert.ThrowsAsync<IOException>(() => BackupStoreSession.OpenForBackupAsync(destination, CancellationToken.None));
            Assert.Empty(Directory.EnumerateFileSystemEntries(other));
        }
        finally { WindowsFixture.RemoveJunction(workspace, store); }
    }

    [Theory]
    [InlineData("catalog.db")]
    [InlineData("catalog.db-wal")]
    [InlineData("catalog.db-shm")]
    [InlineData("catalog.db-journal")]
    public async Task DatabaseFileSwap_ValidatesTheRetainedHandle(string name)
    {
        using var workspace = new TemporaryWorkspace();
        var root = WindowsFixture.CreateRoot(workspace,"destination");
        using var session = await BackupStoreSession.OpenForBackupAsync(root,CancellationToken.None);
        var path = Path.Combine(session.StorePath,name);
        var outside = Path.Combine(workspace.RootPath,"other-file");
        await File.WriteAllTextAsync(path,"original"); await File.WriteAllTextAsync(outside,"keep");
        await Assert.ThrowsAsync<IOException>(() => session.RunAsync(() => session.ProtectDatabaseFile(name,true,p =>
        {
            File.Delete(p); // Chỉ file fixture tự sinh; đồng bộ tại khoảng giữa check và open cuối.
            Assert.True(WindowsFixture.CreateHardLink(p,outside,IntPtr.Zero));
            return NativeMethods.OpenMutableMetadata(p);
        }),CancellationToken.None));
        Assert.Equal("keep",await File.ReadAllTextAsync(outside));
    }

    [Theory]
    [InlineData("catalog.db-wal")]
    [InlineData("catalog.db-shm")]
    [InlineData("catalog.db-journal")]
    public async Task LateSidecarHardLink_IsRejectedBeforeSqliteCanWrite(string name)
    {
        using var workspace = new TemporaryWorkspace();
        var root = WindowsFixture.CreateRoot(workspace,"destination");
        using var session = await BackupStoreSession.OpenForBackupAsync(root,CancellationToken.None);
        var outside = Path.Combine(workspace.RootPath,"other-file");
        await File.WriteAllBytesAsync(outside,[]);
        await Assert.ThrowsAsync<IOException>(() => SqliteDatabase.OpenAsync(session,CancellationToken.None,() =>
            Assert.True(WindowsFixture.CreateHardLink(Path.Combine(session.StorePath,name),outside,IntPtr.Zero))));
        Assert.Empty(await File.ReadAllBytesAsync(outside));
    }

    internal static string[] Capture(string root) => Directory.EnumerateFileSystemEntries(root, "*", SearchOption.AllDirectories)
        .Select(path => Directory.Exists(path) ? "DIR:" + path : path + ":" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path))))
        .Order(StringComparer.Ordinal).ToArray();
}
