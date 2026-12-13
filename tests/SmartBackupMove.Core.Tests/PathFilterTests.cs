using SmartBackupMove.Core.Planning;

namespace SmartBackupMove.Core.Tests;

public class PathFilterTests
{
    [Theory]
    [InlineData("Đã học/BaiTap.pdf", "*.txt", false)]
    [InlineData("Đã học/BaiTap.PDF", "*.pdf", true)]
    [InlineData("BaiTap.txt", "**/*.txt", true)]
    [InlineData("a/b/BaiTap.txt", "**/*.txt", true)]
    [InlineData("a/b/BaiTap.txt", "a/*.txt", false)]
    public void IncludeGlobs_AreAppliedToRelativePaths(string path, string pattern, bool expected) =>
        Assert.Equal(expected, PathFilter.Includes(path, [pattern]));
}
