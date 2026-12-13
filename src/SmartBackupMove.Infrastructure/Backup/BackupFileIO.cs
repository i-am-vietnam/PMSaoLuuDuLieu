using Microsoft.Win32.SafeHandles;
using SmartBackupMove.Core.Models;
using SmartBackupMove.Infrastructure.Windows;

namespace SmartBackupMove.Infrastructure.Backup;

public sealed record DestinationCapacity(long AvailableBytes, string FileSystem);

public class BackupFileIO
{
    public virtual void Checkpoint(string point,Guid operationId) { }
    public virtual void FlushRecoveryToDisk(FileStream stream) => stream.Flush(flushToDisk:true);
    public virtual FileIdentity ReadRootIdentity(string path,CancellationToken ct)
    {
        using var lease=DirectoryReadLease.Acquire(path,ct);
        return NativeMethods.GetInfo(lease.RootHandle,path).Identity;
    }
    public virtual Stream OpenRead(SafeFileHandle handle,string path) => new FileStream(handle,FileAccess.Read,64*1024,isAsync:true);
    public virtual FileStream CreateStaging(string path) => new(path,FileMode.CreateNew,FileAccess.Write,FileShare.None,64*1024,FileOptions.Asynchronous | FileOptions.SequentialScan);
    public virtual DestinationCapacity GetCapacity(string root)
    {
        var drive = new DriveInfo(Path.GetPathRoot(root)!);
        return new(drive.AvailableFreeSpace,drive.DriveFormat);
    }
    public virtual void MoveNoReplace(string source,string destination) => File.Move(source,destination,overwrite:false);
}
