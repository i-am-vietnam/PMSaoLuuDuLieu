using SmartBackupMove.Core.Models;

namespace SmartBackupMove.Core.Tests;

public class ContentKeyTests
{
    [Theory]
    [InlineData(-1, "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    [InlineData(0, "")]
    [InlineData(0, "ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789")]
    [InlineData(0, "gggggggggggggggggggggggggggggggggggggggggggggggggggggggggggggggg")]
    [InlineData(0, null)]
    public void InvalidContentKey_IsRejected(long length, string? hash)
    {
        Assert.ThrowsAny<ArgumentException>(() => new ContentKey(length, hash!));
    }

    [Fact]
    public void EmptyContentKey_HasValueEquality()
    {
        const string hash = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855";
        var first = new ContentKey(0, hash);
        var second = new ContentKey(0, hash);
        Assert.Equal(first, second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
        Assert.NotEqual(first, new ContentKey(1, hash));
    }
}
