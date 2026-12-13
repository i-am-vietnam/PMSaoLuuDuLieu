using System.Diagnostics;
using SmartBackupMove.Core.Models;
using SmartBackupMove.Core.Planning;
using SmartBackupMove.Infrastructure.Persistence;
using SmartBackupMove.Infrastructure.Storage;
using SmartBackupMove.Infrastructure.Windows;

namespace SmartBackupMove.Infrastructure.Backup;

internal sealed class BackupRunContext(BackupPlan plan,CatalogJob job,CatalogRoot source,CatalogRoot destination,
    SqliteBackupCatalog catalog,BackupStoreSession session,BackupFileIO io,IProgress<JobProgress>? progress,
    DirectoryReadLease sourceLease,DirectoryReadLease destinationLease)
{
    internal BackupPlan Plan {get;}=plan;
    internal CatalogJob Job {get;}=job;
    internal CatalogRoot Source {get;}=source;
    internal CatalogRoot Destination {get;}=destination;
    internal SqliteBackupCatalog Catalog {get;}=catalog;
    internal SqliteOperationJournal Journal {get;}=new(catalog);
    internal BackupStoreSession Session {get;}=session;
    internal BackupFileIO IO {get;}=io;
    internal List<ContentLocation> Locations {get;}=[];
    private readonly Stopwatch watch=Stopwatch.StartNew();
    private long lastProgress=-100,bytesRead,bytesCopied,filesCompleted;

    internal void CheckRoots(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if(NativeMethods.GetInfo(sourceLease.RootHandle,Source.DisplayPath).Identity!=Plan.SourceRootIdentity ||
            NativeMethods.GetInfo(destinationLease.RootHandle,Destination.DisplayPath).Identity!=Plan.DestinationRootIdentity ||
            IO.ReadRootIdentity(Source.DisplayPath,ct)!=Plan.SourceRootIdentity ||
            IO.ReadRootIdentity(Destination.DisplayPath,ct)!=Plan.DestinationRootIdentity)
            throw new BackupFileException("DestinationVolumeChanged: định danh root/volume thay đổi; cần quét lại.",OperationState.NeedsRescan);
    }
    internal void Report(string phase,string? path,long read=0,long copied=0,bool complete=false)
    {
        bytesRead+=read; bytesCopied+=copied; if(complete) filesCompleted++;
        if(progress is null || (!complete && watch.ElapsedMilliseconds-lastProgress<100)) return;
        lastProgress=watch.ElapsedMilliseconds;
        progress.Report(new(phase,filesCompleted,Plan.Actions.Length,bytesRead,bytesCopied,path));
    }

    internal static string DataPath(string root,string relative,bool destination)
    {
        var path=destination ? SqliteBackupCatalog.ValidateDestinationPath(relative) : ConflictPolicy.NormalizeRelativePath(relative);
        return Path.GetFullPath(Path.Combine(root,path));
    }
}

internal sealed class BackupFileException(string message,OperationState state) : IOException(message)
{internal OperationState State {get;}=state;}
internal sealed record CommittedBackupFile(BackupFileResult Result,ContentLocation? Location);
