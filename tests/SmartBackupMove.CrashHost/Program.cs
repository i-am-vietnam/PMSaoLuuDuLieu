using System.Diagnostics;
using Microsoft.Data.Sqlite;
using SmartBackupMove.Core.Models;
using SmartBackupMove.Infrastructure.Backup;
using SmartBackupMove.Infrastructure.Persistence;
using SmartBackupMove.Infrastructure.Planning;
using SmartBackupMove.Infrastructure.Storage;

if(args.Length!=5) return 2;
var fixture=Path.GetFullPath(args[0]);
if(!Guid.TryParse(File.ReadAllText(Path.Combine(fixture,".smartbackup-test-owner")),out _)) return 3;
var boundary=fixture.TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
var source=Path.GetFullPath(args[1]); var destination=Path.GetFullPath(args[2]);
if(!source.StartsWith(boundary,StringComparison.OrdinalIgnoreCase) || !destination.StartsWith(boundary,StringComparison.OrdinalIgnoreCase)) return 4;
if(args[3]=="wal")
{
    await using var session=await BackupStoreSession.OpenForBackupAsync(destination,CancellationToken.None);
    _=await SqliteBackupCatalog.OpenAsync(session,CancellationToken.None);
    using var raw=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=Path.Combine(session.StorePath,"catalog.db"),Pooling=false}.ToString());
    raw.Open(); raw.CreateCollation("WINDOWS_PATH",StringComparer.OrdinalIgnoreCase.Compare);
    using var command=raw.CreateCommand();
    command.CommandText="PRAGMA wal_autocheckpoint=0; UPDATE ContentLocations SET VerifiedUtc='2026-12-12T12:34:56.0000000+00:00';";
    command.ExecuteNonQuery();
    Process.GetCurrentProcess().Kill();
}
else
{
    var plan=(await new PlanningService().BuildAsync(new(source,destination,BackupMode.Backup,[]),CancellationToken.None)).Plan;
    var result=await new BackupExecutor(new CrashIO(args[4])).ExecuteAsync(plan,null,CancellationToken.None);
    return result.IsComplete ? 0 : 5;
}
return 6;

sealed class CrashIO(string point) : BackupFileIO
{
    private int mappings;
    public override void Checkpoint(string current,Guid operationId)
    {if(current==point || current=="AfterMapping" && point=="AfterMapping2" && ++mappings==2) Process.GetCurrentProcess().Kill();}
}
