using SmartBackupMove.Core.Models;
using SmartBackupMove.Infrastructure.FileSystem;
using SmartBackupMove.Infrastructure.Storage;
using SmartBackupMove.Infrastructure.Windows;

namespace SmartBackupMove.Infrastructure.Backup;

internal sealed class BaselineFileSession : IAsyncDisposable
{
    private readonly List<IDisposable> handles=[];
    private Stream? stream;
    internal VerificationState State {get;private set;}=VerificationState.Missing;
    internal string? Error {get;private set;}

    internal static async Task<BaselineFileSession> OpenAsync(string root,ContentLocation location,CancellationToken ct)
    {
        var session=new BaselineFileSession();
        if(location.State!=LocationState.Committed) {session.State=VerificationState.Mismatch; session.Error="Location cần xem xét trong catalog."; return session;}
        try
        {
            var path=BackupRunContext.DataPath(root,location.DestinationRelativePath,true);
            session.handles.Add(DirectoryReadLease.Acquire(Path.GetDirectoryName(path)!,ct));
            session.handles.Add(BackupStoreSession.OpenRegularMetadata(path,mutable:false));
            var handle=NativeMethods.OpenData(path); session.handles.Add(handle);
            var info=NativeMethods.GetInfo(handle,path);
            session.stream=new FileStream(handle,FileAccess.Read,64*1024,isAsync:true);
            var key=await new Sha256ContentHasher().ComputeAsync(session.stream,ct).ConfigureAwait(false);
            session.State=info.Identity==location.Identity && key==location.ContentKey ? VerificationState.BytesEqual : VerificationState.Mismatch;
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
        {session.Error=ex.Message; await session.DisposeAsync().ConfigureAwait(false);}
        catch {await session.DisposeAsync().ConfigureAwait(false); throw;}
        return session;
    }
    public async ValueTask DisposeAsync()
    {
        if(stream is not null) {await stream.DisposeAsync().ConfigureAwait(false); stream=null;}
        for(var i=handles.Count-1;i>=0;i--) handles[i].Dispose(); handles.Clear();
    }
}
