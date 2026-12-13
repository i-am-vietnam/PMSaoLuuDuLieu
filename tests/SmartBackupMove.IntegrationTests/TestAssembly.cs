using System.Runtime.Versioning;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace SmartBackupMove.IntegrationTests;

public class TestAssembly
{
    [Fact]
    public void IntegrationAssembly_TargetsNet10Windows()
    {
        var target = typeof(TestAssembly).Assembly.GetCustomAttributes(typeof(TargetFrameworkAttribute), false)
            .Cast<TargetFrameworkAttribute>().Single();
        var platform = typeof(TestAssembly).Assembly.GetCustomAttributes(typeof(TargetPlatformAttribute), false)
            .Cast<TargetPlatformAttribute>().Single();
        Assert.Equal(".NETCoreApp,Version=v10.0", target.FrameworkName);
        Assert.StartsWith("Windows", platform.PlatformName, StringComparison.OrdinalIgnoreCase);
    }
}
