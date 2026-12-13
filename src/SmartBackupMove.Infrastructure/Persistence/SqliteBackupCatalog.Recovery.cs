using SmartBackupMove.Core.Models;

namespace SmartBackupMove.Infrastructure.Persistence;

public sealed partial class SqliteBackupCatalog
{
    internal Task PrepareRecoveryAsync(Guid operationId,CancellationToken ct) => Database.RunAsync(()=>
    {
        using var tx=Database.Connection.BeginTransaction();
        if(Database.Execute("""
            UPDATE Operations SET State='StagingVerified',ErrorCode='UserReverified'
            WHERE OperationId=$id AND Resolution='Pending' AND ExpectedLength IS NOT NULL AND StagingFileId IS NOT NULL
              AND NOT EXISTS(SELECT 1 FROM SourceMappings WHERE OperationId=$id);
            """,tx,("$id",operationId))!=1) throw new InvalidOperationException("Operation thiếu chứng cứ, đã đối soát hoặc đã có mapping.");
        ct.ThrowIfCancellationRequested(); tx.Commit(); return true;
    },ct);

    internal Task ResolveOperationAsync(Guid operationId,string resolution,CancellationToken ct) => Database.RunAsync(()=>
    {
        if(resolution is not ("Adopted" or "Resumed" or "Discarded" or "Orphaned")) throw new ArgumentException("Resolution không hợp lệ.");
        using var tx=Database.Connection.BeginTransaction();
        if(Database.Execute("UPDATE Operations SET Resolution=$resolution WHERE OperationId=$id AND Resolution='Pending';",tx,("$id",operationId),("$resolution",resolution))!=1)
            throw new InvalidOperationException("Operation đã được đối soát hoặc không tồn tại.");
        ct.ThrowIfCancellationRequested(); tx.Commit(); return true;
    },ct);

    internal Task AcknowledgeJobAsync(Guid jobId,CancellationToken ct) => Database.RunAsync(()=>
    {
        using var tx=Database.Connection.BeginTransaction();
        if(Database.Execute("""
            UPDATE Jobs SET RecoveryResolved=1 WHERE JobId=$id AND ManifestDurable=0
              AND NOT EXISTS(SELECT 1 FROM SourceMappings WHERE JobId=$id)
              AND NOT EXISTS(SELECT 1 FROM Operations WHERE JobId=$id AND Resolution='Pending');
            """,tx,("$id",jobId))!=1) throw new InvalidOperationException("Job còn mapping chưa xuất manifest phần hoặc operation chưa đối soát.");
        ct.ThrowIfCancellationRequested(); tx.Commit(); return true;
    },ct);

    internal Task AcknowledgeLocationLossAsync(Guid locationId,CancellationToken ct) => Database.RunAsync(()=>
    {
        using var tx=Database.Connection.BeginTransaction();
        if(Database.Execute("UPDATE ContentLocations SET State='Invalid',RecoveryAcknowledged=1 WHERE LocationId=$id;",tx,("$id",locationId))!=1)
            throw new InvalidOperationException("Không có location để vô hiệu.");
        ct.ThrowIfCancellationRequested(); tx.Commit(); return true;
    },ct);

    internal Task RecordPartialPublicationAsync(Guid jobId,Guid publicationId,CancellationToken ct) => Database.RunAsync(()=>
    {
        using var tx=Database.Connection.BeginTransaction();
        if(Convert.ToInt64(Database.Scalar("""
            SELECT COUNT(*) FROM Operations o WHERE o.JobId=$id AND o.Resolution='Pending'
              AND NOT EXISTS(SELECT 1 FROM SourceMappings m WHERE m.OperationId=o.OperationId);
            """,tx,("$id",jobId)))!=0) throw new InvalidOperationException("Còn operation chưa được người dùng đối soát.");
        if(Database.Execute("UPDATE Jobs SET PartialManifestId=$publication,RecoveryResolved=1 WHERE JobId=$id AND ManifestDurable=0 AND RecoveryResolved=0;",tx,
            ("$id",jobId),("$publication",publicationId))!=1) throw new InvalidOperationException("Job đã hoàn tất/đối soát hoặc không tồn tại.");
        Database.Execute("UPDATE Operations SET Resolution='Acknowledged' WHERE JobId=$id AND Resolution='Pending' AND EXISTS(SELECT 1 FROM SourceMappings m WHERE m.OperationId=Operations.OperationId);",tx,("$id",jobId));
        ct.ThrowIfCancellationRequested(); tx.Commit(); return true;
    },ct);
}
