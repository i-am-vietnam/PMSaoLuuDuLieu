using SmartBackupMove.Infrastructure.Windows;

namespace SmartBackupMove.IntegrationTests;

public class NativeRenameTests
{
    [Fact]
    public async Task HandleRename_KeepsIdentityAndBytes_AndCanUndoWithoutReplace()
    {
        using var workspace=new TemporaryWorkspace();var root=WindowsFixture.CreateRoot(workspace,"root");
        var source=Path.Combine(root,"source.txt");var target=Path.Combine(root,"quarantine.txt");await File.WriteAllTextAsync(source,"abc");
        using(var parent=DirectoryReadLease.Acquire(root,CancellationToken.None))
        using(var handle=NativeMethods.OpenMoveSource(source))
        {
            var identity=NativeMethods.GetInfo(handle,source).Identity;
            NativeMethods.RenameByHandle(handle,target);Assert.Equal(identity,NativeMethods.GetInfo(handle,target).Identity);
            Assert.Equal(Path.GetFullPath(target),NativeMethods.GetFinalPath(handle,target),StringComparer.OrdinalIgnoreCase);
            NativeMethods.RenameByHandle(handle,source);Assert.Equal(identity,NativeMethods.GetInfo(handle,source).Identity);
        }
        Assert.Equal("abc",await File.ReadAllTextAsync(source));Assert.False(File.Exists(target));
    }
    [Fact]
    public async Task HandleRename_OccupiedTargetDoesNotReplace()
    {
        using var workspace=new TemporaryWorkspace();var source=Path.Combine(workspace.RootPath,"source.txt");var target=Path.Combine(workspace.RootPath,"target.txt");
        await File.WriteAllTextAsync(source,"source");await File.WriteAllTextAsync(target,"winner");
        using(var handle=NativeMethods.OpenMoveSource(source)) Assert.Throws<IOException>(()=>NativeMethods.RenameByHandle(handle,target));
        Assert.Equal("source",await File.ReadAllTextAsync(source));Assert.Equal("winner",await File.ReadAllTextAsync(target));
    }
    [Fact]
    public async Task MoveHandle_BlocksWriterDeleteAndParentReplacement()
    {
        using var workspace=new TemporaryWorkspace();var root=WindowsFixture.CreateRoot(workspace,"container");var source=Path.Combine(root,"source.txt");await File.WriteAllTextAsync(source,"abc");
        using var parent=DirectoryReadLease.Acquire(root,CancellationToken.None);using var handle=NativeMethods.OpenMoveSource(source);
        Assert.Throws<IOException>(()=>File.Open(source,FileMode.Open,FileAccess.Write,FileShare.ReadWrite|FileShare.Delete));
        Assert.Throws<IOException>(()=>File.Move(source,Path.Combine(root,"other.txt"),false));
        Assert.Throws<IOException>(()=>Directory.Move(root,Path.Combine(workspace.RootPath,"other-root")));
    }
}
