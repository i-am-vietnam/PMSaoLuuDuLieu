using System.Security.Cryptography;
using SmartBackupMove.Infrastructure.FileSystem;
using Xunit.Abstractions;

namespace SmartBackupMove.IntegrationTests;

public class StreamingContentTests(ITestOutputHelper output)
{
    [Fact]
    public async Task EmptyFile_HasKnownContentKey()
    {
        using var workspace = new TemporaryWorkspace();
        var path = Path.Combine(workspace.RootPath, "rỗng.txt");
        using (File.Create(path)) { }
        await using var stream = File.OpenRead(path);
        var key = await new Sha256ContentHasher().ComputeAsync(stream, CancellationToken.None);
        Assert.Equal(0, key.Length);
        Assert.Equal("e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855", key.Sha256Hex);
    }

    [Fact]
    public async Task SameSizeAndTimeDifferentBytes_HaveDifferentContentKeys()
    {
        using var workspace = new TemporaryWorkspace();
        var first = Path.Combine(workspace.RootPath, "a");
        var second = Path.Combine(workspace.RootPath, "b");
        await File.WriteAllTextAsync(first, "abc");
        await File.WriteAllTextAsync(second, "abd");
        var time = new DateTime(2026, 12, 12, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(first, time);
        File.SetLastWriteTimeUtc(second, time);
        await using var a = File.OpenRead(first);
        await using var b = File.OpenRead(second);
        var hasher = new Sha256ContentHasher();
        var keyA = await hasher.ComputeAsync(a, CancellationToken.None);
        var keyB = await hasher.ComputeAsync(b, CancellationToken.None);
        Assert.Equal(3, keyA.Length);
        Assert.Equal(keyA.Length, keyB.Length);
        Assert.NotEqual(keyA, keyB);
    }

    [Fact]
    public async Task CancelDuringHash_ReturnsNoKey()
    {
        using var cancellation = new CancellationTokenSource();
        using var stream = new ControlledReadStream(new byte[200_000], 10_000, cancellation);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new Sha256ContentHasher().ComputeAsync(stream, cancellation.Token));
        Assert.True(stream.ReadCalls > 0);
    }

    [Fact]
    public async Task ReadFailure_ReturnsNoKey()
    {
        using var stream = new ControlledReadStream(new byte[100], 3, failAfterRead: true);
        await Assert.ThrowsAsync<IOException>(() => new Sha256ContentHasher().ComputeAsync(stream, CancellationToken.None));
    }

    [Fact]
    public async Task ByteComparer_HandlesDifferentShortReadBoundaries()
    {
        var bytes = Enumerable.Range(0, 10_001).Select(i => (byte)i).ToArray();
        using var a = new ControlledReadStream(bytes, 7);
        using var b = new ControlledReadStream(bytes, 23);
        Assert.True(await new StreamingByteComparer().AreEqualAsync(a, b, CancellationToken.None));
    }

    [Fact]
    public async Task ByteComparer_DifferentBytesAreRejected()
    {
        using var a = new MemoryStream([1, 2, 3]);
        using var b = new MemoryStream([1, 2, 4]);
        Assert.False(await new StreamingByteComparer().AreEqualAsync(a, b, CancellationToken.None));
    }

    [Fact]
    public async Task ByteComparer_DifferentLengthDoesNotReadEitherStream()
    {
        using var a = new ControlledReadStream(new byte[2], 1);
        using var b = new ControlledReadStream(new byte[3], 1);
        Assert.False(await new StreamingByteComparer().AreEqualAsync(a, b, CancellationToken.None));
        Assert.Equal(0, a.ReadCalls);
        Assert.Equal(0, b.ReadCalls);
    }

    [Fact]
    public async Task ByteComparer_CanBeCancelled()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        using var a = new MemoryStream([1]);
        using var b = new MemoryStream([1]);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new StreamingByteComparer().AreEqualAsync(a, b, cancellation.Token));
    }

    [Fact]
    public async Task Hash200MiB_ManagedMemoryGrowthStaysBelow50MiB()
    {
        using var workspace = new TemporaryWorkspace();
        var path = Path.Combine(workspace.RootPath, "large.bin");
        var buffer = new byte[1024 * 1024];
        RandomNumberGenerator.Fill(buffer);
        using var expectedHash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
            for (var i = 0; i < 200; i++)
            {
                await output.WriteAsync(buffer);
                expectedHash.AppendData(buffer);
            }
        var expected = Convert.ToHexStringLower(expectedHash.GetHashAndReset());
        var baseline = GC.GetTotalMemory(true);
        var peak = baseline;
        await using var input = File.OpenRead(path);
        await using var observed = new ObservedReadStream(input, () => peak = Math.Max(peak, GC.GetTotalMemory(false)));
        var key = await new Sha256ContentHasher().ComputeAsync(observed, CancellationToken.None);
        Assert.Equal(200L * 1024 * 1024, key.Length);
        Assert.Equal(expected, key.Sha256Hex);
        output.WriteLine($"File bytes: {key.Length}; managed memory growth: {peak - baseline} bytes; limit: {50L * 1024 * 1024} bytes.");
        Assert.True(peak - baseline < 50L * 1024 * 1024, $"Managed memory growth: {peak - baseline:N0} bytes");
    }
}

internal sealed class ControlledReadStream(byte[] bytes, int chunkSize, CancellationTokenSource? cancelAfterRead = null,
    bool failAfterRead = false) : MemoryStream(bytes)
{
    public int ReadCalls { get; private set; }
    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ReadCalls++;
        if (failAfterRead && ReadCalls > 1)
            throw new IOException("Lỗi đọc có chủ đích trong test");
        var read = base.Read(buffer.Span[..Math.Min(buffer.Length, chunkSize)]);
        cancelAfterRead?.Cancel();
        return ValueTask.FromResult(read);
    }
}

internal sealed class ObservedReadStream(Stream inner, Action observed) : Stream
{
    public override bool CanRead => true;
    public override bool CanSeek => inner.CanSeek;
    public override bool CanWrite => false;
    public override long Length => inner.Length;
    public override long Position { get => inner.Position; set => inner.Position = value; }
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        var count = await inner.ReadAsync(buffer, cancellationToken);
        observed();
        return count;
    }
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
    public override void Flush() => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
