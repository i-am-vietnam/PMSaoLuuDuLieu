using System.Text.Json;
using SmartBackupMove.Core.Models;
using SmartBackupMove.Infrastructure.Storage;
using SmartBackupMove.Infrastructure.Windows;

namespace SmartBackupMove.Infrastructure.Cleanup;

internal sealed record QuarantineOwner(int SchemaVersion,Guid StoreId,FileIdentity SourceRootIdentity,FileIdentity QuarantineRootIdentity,DateTimeOffset CreatedUtc);
internal sealed class QuarantineLease : IDisposable
{
    private readonly List<IDisposable> resources=[];
    internal string Root {get;private set;}="";
    internal static QuarantineLease Open(string root,Guid storeId,FileIdentity sourceRoot,bool create,CancellationToken ct)
    {
        var lease=new QuarantineLease();
        try
        {
            lease.Root=Path.GetFullPath(root);
            lease.resources.Add(DirectoryReadLease.Acquire(Path.GetDirectoryName(lease.Root)!,ct));
            var created=!Path.Exists(lease.Root);
            if(created) {if(!create) throw new IOException("Thiếu quarantine có marker.");NativeMethods.CreateNewDirectory(lease.Root);}
            var directory=DirectoryReadLease.Acquire(lease.Root,ct);lease.resources.Add(directory);
            var identity=NativeMethods.GetInfo(directory.RootHandle,lease.Root).Identity;
            if(identity.VolumeId!=sourceRoot.VolumeId) throw new IOException("Quarantine phải cùng volume nguồn.");
            var marker=Path.Combine(lease.Root,".smartbackup-quarantine-owner.json");
            if(created)
            {
                if(Directory.EnumerateFileSystemEntries(lease.Root).Any()) throw new IOException("Quarantine mới bị thay đổi; không nhận quyền sở hữu.");
                using var output=new FileStream(marker,FileMode.CreateNew,FileAccess.Write,FileShare.None);
                JsonSerializer.Serialize(output,new QuarantineOwner(1,storeId,sourceRoot,identity,DateTimeOffset.UtcNow));output.Flush(true);
            }
            lease.resources.Add(BackupStoreSession.OpenRegularMetadata(marker,false));
            using var handle=NativeMethods.OpenData(marker);using var input=new FileStream(handle,FileAccess.Read);
            if(input.Length>16384) throw new IOException("Marker quarantine quá lớn.");
            var owner=JsonSerializer.Deserialize<QuarantineOwner>(input);
            if(owner is null||owner.SchemaVersion!=1||owner.StoreId!=storeId||owner.SourceRootIdentity!=sourceRoot||owner.QuarantineRootIdentity!=identity||owner.CreatedUtc==default||owner.CreatedUtc.Offset!=TimeSpan.Zero)
                throw new IOException("Marker/identity quarantine không hợp lệ; không đổi tên.");
            return lease;
        }
        catch {lease.Dispose();throw;}
    }
    internal static string RootFor(CleanupOperation operation)
    {
        var full=Path.GetFullPath(operation.QuarantinePath);var parent=Path.GetDirectoryName(full)!;
        if(Path.GetFileName(full)!="content"||!Guid.TryParse(Path.GetFileName(parent),out var id)||id!=operation.OperationId)
            throw new IOException("Quarantine path không thuộc OperationId/content.");
        return Path.GetDirectoryName(parent)!;
    }
    public void Dispose() {for(var i=resources.Count-1;i>=0;i--) resources[i].Dispose();resources.Clear();}
}
