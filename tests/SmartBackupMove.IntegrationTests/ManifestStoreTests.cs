using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Security.AccessControl;
using System.Security.Principal;
using SmartBackupMove.Core.Models;
using SmartBackupMove.Core.Planning;
using SmartBackupMove.Infrastructure.Storage;
using SmartBackupMove.Infrastructure.FileSystem;

namespace SmartBackupMove.IntegrationTests;

public class ManifestStoreTests
{
    [Fact]
    public async Task SharedContentManifest_PreservesEverySourceNameAndReopensIndependently()
    {
        using var workspace = new TemporaryWorkspace();
        var root = WindowsFixture.CreateRoot(workspace,"destination");
        BackupManifest manifest;
        using (var session = await BackupStoreSession.OpenForBackupAsync(root,CancellationToken.None))
        {
            manifest = await CreateManifest(root);
            var path = await new ManifestStore(session).PublishAsync(manifest,CancellationToken.None);
            Assert.Equal(Path.Combine(session.StorePath,"manifests",manifest.JobId + ".json"),path);
            Assert.Empty(Directory.EnumerateFiles(Path.GetDirectoryName(path)!,"*.tmp"));
            var json = JsonDocument.Parse(await File.ReadAllTextAsync(path,Encoding.UTF8));
            using (json) Assert.Equal(2,json.RootElement.GetProperty("Mappings").GetArrayLength());
        }
        using var reopened = await BackupStoreSession.OpenForBackupAsync(root,CancellationToken.None);
        var read = await new ManifestStore(reopened).ReadAsync(manifest.JobId,CancellationToken.None);
        Assert.Equal(new[] { @"Đã học\Bài tập.pdf", @"Tên khác\bản.docx" },read.Mappings.Select(m => m.SourceRelativePath));
        Assert.Equal(read.Mappings[0].ContentKey,read.Mappings[1].ContentKey);
        Assert.Equal(read.Mappings[0].DestinationRelativePath,read.Mappings[1].DestinationRelativePath);
        Assert.Equal(manifest.SourceRoot,read.SourceRoot);
        Assert.Equal(manifest.DestinationRoot,read.DestinationRoot);
    }

    public static IEnumerable<object[]> InvalidPaths()
    {
        foreach (var path in new[] { @"..\outside",@"a\..\outside",@"C:\absolute",@"\rooted",@"\\server\share\file",@"\\?\C:\device",@"\\.\NUL","CON","NUL.txt",@"a\COM1.txt",@"a\LPT¹.txt","CONIN$","CONOUT$","CLOCK$","file:ads","a//b","a/./b","a/","a. ","" })
        { yield return [path,false]; yield return [path,true]; }
    }

    [Theory]
    [MemberData(nameof(InvalidPaths))]
    public async Task UntrustedManifest_RejectsUnsafeSourceAndDestinationPaths(string path,bool destination)
    {
        using var workspace = new TemporaryWorkspace();
        var root = WindowsFixture.CreateRoot(workspace,"destination");
        using var session = await BackupStoreSession.OpenForBackupAsync(root,CancellationToken.None);
        var manifest = await CreateManifest(root);
        var json = JsonSerializer.SerializeToNode(manifest)!;
        json["Mappings"]![0]![destination ? "DestinationRelativePath" : "SourceRelativePath"] = path;
        await WriteUntrusted(session,manifest.JobId,json.ToJsonString());
        await Assert.ThrowsAsync<InvalidDataException>(() => new ManifestStore(session).ReadAsync(manifest.JobId,CancellationToken.None));
    }

    [Theory]
    [InlineData("SchemaVersion","2")]
    [InlineData("SchemaVersion","null")]
    [InlineData("JobId","\"00000000-0000-0000-0000-000000000000\"")]
    [InlineData("Mode","99")]
    [InlineData("CreatedUtc","\"2026-12-12T10:00:00+07:00\"")]
    [InlineData("PlanDigest","\"bad\"")]
    [InlineData("Mappings","null")]
    [InlineData("Errors","null")]
    [InlineData("SourceRoot","null")]
    public async Task UntrustedManifest_RejectsInvalidRequiredValues(string field,string value)
    {
        using var workspace = new TemporaryWorkspace();
        var root = WindowsFixture.CreateRoot(workspace,"destination");
        using var session = await BackupStoreSession.OpenForBackupAsync(root,CancellationToken.None);
        var manifest = await CreateManifest(root);
        var json = JsonSerializer.SerializeToNode(manifest)!;
        json[field] = JsonNode.Parse(value);
        await WriteUntrusted(session,manifest.JobId,json.ToJsonString());
        await Assert.ThrowsAsync<InvalidDataException>(() => new ManifestStore(session).ReadAsync(manifest.JobId,CancellationToken.None));
    }

    [Theory]
    [InlineData("Mappings")]
    [InlineData("Errors")]
    [InlineData("SchemaVersion")]
    [InlineData("JobId")]
    [InlineData("PlanId")]
    [InlineData("PlanDigest")]
    [InlineData("Mode")]
    [InlineData("CreatedUtc")]
    [InlineData("ScanComplete")]
    [InlineData("SourceRoot")]
    [InlineData("DestinationRoot")]
    public async Task UntrustedManifest_RejectsMissingRequiredFields(string field)
    {
        using var workspace = new TemporaryWorkspace();
        var root = WindowsFixture.CreateRoot(workspace,"destination");
        using var session = await BackupStoreSession.OpenForBackupAsync(root,CancellationToken.None);
        var manifest = await CreateManifest(root);
        var json = JsonSerializer.SerializeToNode(manifest)!.AsObject(); json.Remove(field);
        await WriteUntrusted(session,manifest.JobId,json.ToJsonString());
        await Assert.ThrowsAsync<InvalidDataException>(() => new ManifestStore(session).ReadAsync(manifest.JobId,CancellationToken.None));
    }

    [Fact]
    public async Task InvalidContentKeyOrMissingMappingField_IsRejected()
    {
        using var workspace = new TemporaryWorkspace();
        var root = WindowsFixture.CreateRoot(workspace,"destination");
        using var session = await BackupStoreSession.OpenForBackupAsync(root,CancellationToken.None);
        var manifest = await CreateManifest(root);
        foreach (var variant in new[] { "hash","length","field","duplicate","staging","duplicate-json" })
        {
            var json = JsonSerializer.SerializeToNode(manifest)!;
            var mapping = json["Mappings"]![0]!.AsObject();
            if (variant == "hash") mapping["ContentKey"]!["Sha256Hex"] = "bad";
            if (variant == "length") mapping["ContentKey"]!["Length"] = -1;
            if (variant == "field") mapping.Remove("SourceIdentity");
            if (variant == "duplicate") json["Mappings"]![1]!["SourceRelativePath"] = manifest.Mappings[0].SourceRelativePath;
            if (variant == "staging") mapping["DestinationRelativePath"] = @".smartbackup\staging\part";
            var text = json.ToJsonString();
            if (variant == "duplicate-json") text = text.Replace("\"SchemaVersion\":1","\"SchemaVersion\":2,\"SchemaVersion\":1",StringComparison.Ordinal);
            await WriteUntrusted(session,manifest.JobId,text);
            await Assert.ThrowsAsync<InvalidDataException>(() => new ManifestStore(session).ReadAsync(manifest.JobId,CancellationToken.None));
        }
    }

    [Fact]
    public async Task PublishDoesNotOverwriteAndCancelledPublishNeverHasFinalFile()
    {
        using var workspace = new TemporaryWorkspace();
        var root = WindowsFixture.CreateRoot(workspace,"destination");
        using var session = await BackupStoreSession.OpenForBackupAsync(root,CancellationToken.None);
        var manifest = await CreateManifest(root);
        var store = new ManifestStore(session);
        var final = await store.PublishAsync(manifest,CancellationToken.None);
        var before = await File.ReadAllBytesAsync(final);
        await Assert.ThrowsAsync<IOException>(() => store.PublishAsync(manifest,CancellationToken.None));
        Assert.Equal(before,await File.ReadAllBytesAsync(final));
        var other = manifest with { JobId=Guid.NewGuid() };
        using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.PublishAsync(other,cancelled.Token));
        Assert.False(File.Exists(Path.Combine(session.StorePath,"manifests",other.JobId+".json")));
    }

    [Fact]
    public async Task ManifestWriteFailure_LeavesNoPublishedManifestOrCleanupPermission()
    {
        using var workspace = new TemporaryWorkspace();
        var root = WindowsFixture.CreateRoot(workspace,"destination");
        using var session = await BackupStoreSession.OpenForBackupAsync(root,CancellationToken.None);
        var manifest = await CreateManifest(root);
        var directory = new DirectoryInfo(Path.Combine(session.StorePath,"manifests"));
        var original = directory.GetAccessControl();
        var denied = directory.GetAccessControl();
        denied.AddAccessRule(new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!,FileSystemRights.CreateFiles,AccessControlType.Deny));
        directory.SetAccessControl(denied);
        try
        {
            await Assert.ThrowsAnyAsync<IOException>(() => new ManifestStore(session).PublishAsync(manifest,CancellationToken.None));
            Assert.False(File.Exists(Path.Combine(directory.FullName,manifest.JobId+".json")));
            Assert.False(CleanupPolicy.Evaluate(new() { ManifestDurable=false }).Eligible);
        }
        finally { directory.SetAccessControl(original); }
    }

    [Theory]
    [InlineData(false,false)]
    [InlineData(false,true)]
    [InlineData(true,false)]
    [InlineData(true,true)]
    public async Task InconsistentMappings_AreRejectedOnReadAndPublish(bool destinationCollision,bool publish)
    {
        using var workspace = new TemporaryWorkspace();
        var root = WindowsFixture.CreateRoot(workspace,"destination");
        using var session = await BackupStoreSession.OpenForBackupAsync(root,CancellationToken.None);
        var manifest = await CreateManifest(root);
        manifest = destinationCollision
            ? manifest with {Mappings=[manifest.Mappings[0],manifest.Mappings[1] with {ContentKey=new(3,new string('b',64))}]}
            : manifest with {Mappings=[manifest.Mappings[0] with {SourceRelativePath="a"},manifest.Mappings[1] with {SourceRelativePath=@"a\b.txt"}]};
        if (publish)
            await Assert.ThrowsAsync<InvalidDataException>(() => new ManifestStore(session).PublishAsync(manifest,CancellationToken.None));
        else
        {
            await WriteUntrusted(session,manifest.JobId,JsonSerializer.Serialize(manifest));
            await Assert.ThrowsAsync<InvalidDataException>(() => new ManifestStore(session).ReadAsync(manifest.JobId,CancellationToken.None));
        }
    }

    internal static async Task<BackupManifest> CreateManifest(string destination)
    {
        var scan = await new FileScanner().ScanAsync(destination,CancellationToken.None);
        var sourceRoot = new CatalogRoot(Guid.NewGuid(),Path.Combine(Path.GetDirectoryName(destination)!,"source"),new("source-volume","source-id"),"NTFS","Read");
        var destinationRoot = new CatalogRoot(Guid.NewGuid(),destination,scan.RootIdentity,"NTFS","ReadWrite");
        return new()
        {
            SchemaVersion=1, JobId=Guid.NewGuid(),PlanId=Guid.NewGuid(),PlanDigest=new string('a',64),SourceRoot=sourceRoot,DestinationRoot=destinationRoot,
            Mode=BackupMode.Backup,CreatedUtc=DateTimeOffset.UtcNow,ScanComplete=true,Errors=[],
            Mappings=[new() {MappingId=Guid.NewGuid(),SourceRelativePath=@"Đã học\Bài tập.pdf",SourceIdentity=new("s","one"),ContentKey=CatalogRecoveryTests.Key,DestinationRelativePath=@"đích\saved.dat",Verification=VerificationState.BytesEqual,OriginalMetadata="{}"},
                new() {MappingId=Guid.NewGuid(),SourceRelativePath=@"Tên khác\bản.docx",SourceIdentity=new("s","two"),ContentKey=CatalogRecoveryTests.Key,DestinationRelativePath=@"đích\saved.dat",Verification=VerificationState.BytesEqual,OriginalMetadata="{}"}]
        };
    }
    private static Task WriteUntrusted(BackupStoreSession session,Guid job,string json) =>
        File.WriteAllTextAsync(Path.Combine(session.StorePath,"manifests",job+".json"),json,new UTF8Encoding(false)); // Chỉ fixture tự sinh.
}
