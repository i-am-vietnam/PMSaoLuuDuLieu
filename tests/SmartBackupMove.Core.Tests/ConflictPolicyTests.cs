using SmartBackupMove.Core.Planning;

namespace SmartBackupMove.Core.Tests;

public class ConflictPolicyTests
{
    [Fact]
    public void VersionName_FollowsPattern_AndKeepsExtension()
    {
        var path = ConflictPolicy.CreateVersionPath(@"Đã học\BaiTap.pdf", TestData.Key(), TestData.Time, TestData.PlanId);
        Assert.Equal(@"Đã học\BaiTap.__v_20261212T083000Z_aaaaaaaa_7f921e.pdf", path);
    }

    [Fact]
    public void LongVersionName_TruncatesStemAndKeepsExtension()
    {
        var path = ConflictPolicy.CreateVersionPath(new string('a', 250) + ".pdf", TestData.Key(), TestData.Time, TestData.PlanId);
        Assert.True(path.Length <= 255);
        Assert.EndsWith(".pdf", path);
        Assert.Contains(".__v_20261212T083000Z_aaaaaaaa_7f921e", path);
    }

    [Theory]
    [InlineData(@"..\escape.pdf")]
    [InlineData(@"C:\absolute.pdf")]
    [InlineData(@"\rooted.pdf")]
    [InlineData("a/../b.txt")]
    public void UnsafeRelativePath_IsRejected(string path)
    {
        Assert.Throws<ArgumentException>(() => ConflictPolicy.CreateVersionPath(path, TestData.Key(), TestData.Time, TestData.PlanId));
    }
}
