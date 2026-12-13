using SmartBackupMove.Infrastructure.FileSystem;

namespace SmartBackupMove.IntegrationTests;

public class WindowsPathGuardTests
{
    [Fact]
    public async Task SameRoot_IsRejected()
    {
        using var workspace = new TemporaryWorkspace();
        var root = WindowsFixture.CreateRoot(workspace, "root");
        var result = await new WindowsPathGuard().ValidateAsync(root, root, CancellationToken.None);
        Assert.False(result.IsValid);
        Assert.NotEmpty(result.Errors);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NestedRoots_AreRejected(bool reverse)
    {
        using var workspace = new TemporaryWorkspace();
        var root = WindowsFixture.CreateRoot(workspace, "root");
        var child = WindowsFixture.CreateRoot(workspace, @"root\child");
        var result = await new WindowsPathGuard().ValidateAsync(reverse ? child : root, reverse ? root : child, CancellationToken.None);
        Assert.False(result.IsValid);
    }

    [Fact]
    public async Task PrefixSibling_IsNotChild()
    {
        using var workspace = new TemporaryWorkspace();
        var a = WindowsFixture.CreateRoot(workspace, "Kho");
        var b = WindowsFixture.CreateRoot(workspace, "Kho2");
        var result = await new WindowsPathGuard().ValidateAsync(a, b, CancellationToken.None);
        Assert.True(result.IsValid, string.Join("; ", result.Errors));
        Assert.NotNull(result.SourceIdentity);
        Assert.NotNull(result.DestinationIdentity);
        Assert.NotEqual(result.SourceIdentity, result.DestinationIdentity);
    }

    [JunctionFact]
    public async Task JunctionAlias_OfDestination_IsRejected()
    {
        using var workspace = new TemporaryWorkspace();
        var destination = WindowsFixture.CreateRoot(workspace, "destination");
        var alias = Path.Combine(workspace.RootPath, "alias");
        WindowsFixture.CreateJunction(alias, destination);
        try
        {
            var result = await new WindowsPathGuard().ValidateAsync(alias, destination, CancellationToken.None);
            Assert.False(result.IsValid);
        }
        finally { WindowsFixture.RemoveJunction(workspace, alias); }
    }

    [JunctionFact]
    public async Task NestedRootThroughJunctionAlias_IsRejected()
    {
        using var workspace = new TemporaryWorkspace();
        var destination = WindowsFixture.CreateRoot(workspace, "destination");
        WindowsFixture.CreateRoot(workspace, @"destination\child");
        var alias = Path.Combine(workspace.RootPath, "alias");
        WindowsFixture.CreateJunction(alias, destination);
        try
        {
            var result = await new WindowsPathGuard().ValidateAsync(Path.Combine(alias, "child"), destination, CancellationToken.None);
            Assert.False(result.IsValid);
        }
        finally { WindowsFixture.RemoveJunction(workspace, alias); }
    }
}
