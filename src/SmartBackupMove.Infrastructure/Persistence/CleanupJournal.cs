using SmartBackupMove.Core.Models;
using SmartBackupMove.Core.Planning;
namespace SmartBackupMove.Infrastructure.Persistence;

internal static class CleanupJournal
{
    internal static Task SetUndoAsync(SqliteBackupCatalog catalog,CleanupOperation operation,string relative,bool complete,CancellationToken ct,string? error=null) => catalog.Database.RunAsync(()=>
    {
        relative=ConflictPolicy.NormalizeRelativePath(relative);
        var db=catalog.Database;using var tx=db.Connection.BeginTransaction();
        var sql=complete ? "UPDATE CleanupOperations SET State='SourceRestored',ErrorCode=NULL WHERE OperationId=$id AND State='UndoIntent' AND UndoRelativePath=$path;" :
            "UPDATE CleanupOperations SET State='UndoIntent',UndoRelativePath=$path,UndoConfirmedUtc=$time,ErrorCode=$error WHERE OperationId=$id AND (State IN ('CleanupIntent','SourceQuarantined') OR (State='UndoIntent' AND UndoRelativePath=$path));";
        if(db.Execute(sql,tx,("$id",operation.OperationId),("$path",relative),("$time",DateTimeOffset.UtcNow),("$error",error))!=1) throw new IOException("Trạng thái hoàn tác đã đổi; cần kiểm tra lại.");
        ct.ThrowIfCancellationRequested();tx.Commit();return true;
    },ct);
    internal static Task ErrorAsync(SqliteBackupCatalog catalog,Guid id,Exception ex) => catalog.Database.RunAsync(()=>
    {catalog.Database.Execute("UPDATE CleanupOperations SET ErrorCode=$error WHERE OperationId=$id;",null,("$error",$"{ex.GetType().Name}: {ex.Message}"),("$id",id));return true;},CancellationToken.None);
}
