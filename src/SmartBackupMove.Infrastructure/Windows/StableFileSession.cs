using SmartBackupMove.Core.Models;
using SmartBackupMove.Infrastructure.Persistence;
using SmartBackupMove.Infrastructure.Storage;
namespace SmartBackupMove.Infrastructure.Windows;
public sealed class StableFileSession : IAsyncDisposable
{
    internal readonly SemaphoreSlim Gate=new(1);
    internal readonly List<IDisposable> Resources=[];
    internal BackupStoreSession? Store;
    internal SqliteBackupCatalog Catalog=null!;
    internal FileStream Source=null!,Destination=null!;
    internal CleanupRequest Request=null!;
    internal CleanupOperation Operation=null!;
    internal CleanupContext Evidence=null!;
    internal object Owner=null!;
    internal bool Alive=true;
    private readonly VerificationToken token;
    internal StableFileSession() {token=new(this,()=>Alive);}
    public VerificationToken Token => token;
    public ValueTask DisposeAsync() => new(Task.Run(async ()=>
    {
        await Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if(!Alive) return;Alive=false;
            for(var i=Resources.Count-1;i>=0;i--) Resources[i].Dispose();Resources.Clear();
            if(Store is not null) await Store.DisposeAsync().ConfigureAwait(false);
        }
        finally {Gate.Release();}
    }));
}
