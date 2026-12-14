using SmartBackupMove.Core.Abstractions;
using SmartBackupMove.Core.Models;
using SmartBackupMove.Core.Planning;

namespace SmartBackupMove.Infrastructure.Persistence;

public sealed class SqliteOperationJournal(SqliteBackupCatalog catalog) : IOperationJournal
{
    private readonly SqliteDatabase database = catalog.Database;
    internal Task SetStagingIdentityAsync(Guid operationId,FileIdentity identity,CancellationToken ct) => database.RunAsync(()=>
    {
        using var transaction=database.Connection.BeginTransaction();
        if(database.Execute("UPDATE Operations SET StagingVolumeId=$volume,StagingFileId=$file WHERE OperationId=$id AND State='CopyIntent' AND StagingFileId IS NULL;",transaction,
            ("$volume",identity.VolumeId),("$file",identity.FileId),("$id",operationId))!=1) throw new InvalidOperationException("Không ghi được identity staging mới.");
        ct.ThrowIfCancellationRequested(); transaction.Commit(); return true;
    },ct);
    public Task SetFinalPathAsync(Guid operationId,string relativePath,CancellationToken ct) => database.RunAsync(() =>
    {
        var path=SqliteBackupCatalog.ValidateDestinationPath(relativePath);
        using var transaction=database.Connection.BeginTransaction();
        if(database.Execute("UPDATE Operations SET FinalRelativePath=$path WHERE OperationId=$id AND State IN ('Planned','StagingVerified');",transaction,
            ("$path",path),("$id",operationId))!=1) throw new InvalidOperationException("Không thể đổi final path ở trạng thái này.");
        ct.ThrowIfCancellationRequested(); transaction.Commit(); return true;
    },ct);
    public Task RecordPlannedAsync(JournalOperation operation, CancellationToken ct) => database.RunAsync(() =>
    {
        SqliteBackupCatalog.RequireId(operation.OperationId); SqliteBackupCatalog.RequireId(operation.JobId);
        SqliteBackupCatalog.ValidateIdentity(operation.ExpectedIdentity);
        var source = ConflictPolicy.NormalizeRelativePath(operation.SourceRelativePath);
        if (operation.State != OperationState.Planned || !Enum.IsDefined(operation.Action))
            throw new InvalidOperationException("Operation mới phải ở trạng thái Planned.");
        if (operation.FinalRelativePath is { } final) SqliteBackupCatalog.ValidateDestinationPath(final);
        if (operation.StagingRelativePath is { } staging)
        {
            var path = ConflictPolicy.NormalizeRelativePath(staging);
            if (!path.StartsWith(@".smartbackup\staging\",StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Staging phải thuộc .smartbackup/staging.");
        }
        using var transaction = database.Connection.BeginTransaction();
        database.Execute("""
            INSERT INTO Operations(OperationId,JobId,SourceRelativePath,Action,State,StagingRelativePath,FinalRelativePath,ExpectedVolumeId,ExpectedFileId,ErrorCode,ExpectedLength,ExpectedSha256,SourceMetadata,PreviousMappingId)
            VALUES($id,$job,$source,$action,'Planned',$staging,$final,$volume,$file,$error,$length,$hash,$metadata,$previous);
            """,transaction,
            ("$id",operation.OperationId),("$job",operation.JobId),("$source",source),("$action",operation.Action),
            ("$staging",operation.StagingRelativePath),("$final",operation.FinalRelativePath),
            ("$volume",operation.ExpectedIdentity.VolumeId),("$file",operation.ExpectedIdentity.FileId),("$error",operation.ErrorCode),
            ("$length",operation.ExpectedContentKey?.Length),("$hash",operation.ExpectedContentKey?.Sha256Hex),("$metadata",operation.OriginalMetadata),("$previous",operation.PreviousMappingId));
        database.Execute("UPDATE Jobs SET Status='Planned',ManifestDurable=0 WHERE JobId=$job;",transaction,("$job",operation.JobId));
        ct.ThrowIfCancellationRequested(); transaction.Commit(); return true;
    },ct);

    public Task TransitionAsync(Guid operationId, OperationState expected, OperationState next, CancellationToken ct, string? errorCode = null) => database.RunAsync(() =>
    {
        OperationStateMachine.RequireTransition(expected,next);
        if (next is OperationState.MappingCommitted or OperationState.CleanupEligible or OperationState.CleanupIntent or OperationState.SourceQuarantined)
            throw new InvalidOperationException("Trạng thái này cần transaction mapping hoặc phiên xác minh/manifest mới; journal không tự cấp quyền cleanup.");
        using var transaction = database.Connection.BeginTransaction();
        var actionText = database.Scalar("SELECT Action FROM Operations WHERE OperationId=$id AND State=$expected;",transaction,
            ("$id",operationId),("$expected",expected)) as string;
        if (actionText is null || !Enum.TryParse<ActionKind>(actionText,out var action) || !OperationStateMachine.CanTransition(action,expected,next))
            throw new InvalidOperationException("Operation/action không đúng nhánh thực thi hoặc trạng thái đã thay đổi.");
        if (database.Execute("UPDATE Operations SET State=$next,ErrorCode=$error WHERE OperationId=$id AND State=$expected;",transaction,
            ("$next",next),("$error",errorCode),("$id",operationId),("$expected",expected)) != 1)
            throw new InvalidOperationException("Operation không tồn tại hoặc trạng thái đã thay đổi.");
        ct.ThrowIfCancellationRequested(); transaction.Commit(); return true;
    },ct);

    public Task RecordCleanupIntentAsync(CleanupOperation operation, CancellationToken ct) => database.RunAsync(() =>
    {
        SqliteBackupCatalog.RequireId(operation.OperationId); SqliteBackupCatalog.ValidateIdentity(operation.SourceIdentity);
        var source = ConflictPolicy.NormalizeRelativePath(operation.OriginalRelativePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(operation.QuarantinePath);
        if (operation.State != OperationState.CleanupIntent || operation.ConfirmedUtc.Offset != TimeSpan.Zero ||
            operation.VerifiedUtc is not { Offset: var offset } || offset != TimeSpan.Zero)
            throw new InvalidOperationException("Cleanup intent thiếu xác nhận/xác minh UTC trong phiên.");
        using var transaction = database.Connection.BeginTransaction();
        if (Convert.ToInt64(database.Scalar("""
            SELECT COUNT(*) FROM SourceMappings m JOIN Jobs j ON j.JobId=m.JobId JOIN Operations o ON o.OperationId=m.OperationId
            WHERE m.MappingId=$mapping AND m.SourceRelativePath=$source AND o.State='CleanupEligible' AND j.ManifestDurable=1 AND j.ScanComplete=1 AND j.Status='BackupVerified' AND j.PartialManifestId IS NULL;
            """,transaction,("$mapping",operation.MappingId),("$source",source))) != 1)
            throw new InvalidOperationException("Chưa đủ điều kiện bền vững cho cleanup; giữ nguồn.");
        database.Execute("INSERT INTO CleanupOperations(OperationId,MappingId,OriginalRelativePath,QuarantinePath,SourceVolumeId,SourceFileId,State,ConfirmedUtc,VerifiedUtc) VALUES($id,$mapping,$source,$path,$volume,$file,'CleanupIntent',$confirmed,$verified);",transaction,
            ("$id",operation.OperationId),("$mapping",operation.MappingId),("$source",source),("$path",operation.QuarantinePath),
            ("$volume",operation.SourceIdentity.VolumeId),("$file",operation.SourceIdentity.FileId),("$confirmed",operation.ConfirmedUtc),("$verified",operation.VerifiedUtc));
        ct.ThrowIfCancellationRequested(); transaction.Commit(); return true;
    },ct);

    public Task TransitionCleanupAsync(Guid operationId, OperationState expected, OperationState next, CancellationToken ct) => database.RunAsync(() =>
    {
        OperationStateMachine.RequireTransition(expected,next);
        if (expected != OperationState.CleanupIntent)
            throw new InvalidOperationException("Cleanup journal không tự phục hồi hoặc tái cấp quyền dọn nguồn.");
        using var transaction = database.Connection.BeginTransaction();
        if (database.Execute("UPDATE CleanupOperations SET State=$next WHERE OperationId=$id AND State=$expected;",transaction,
            ("$next",next),("$id",operationId),("$expected",expected)) != 1)
            throw new InvalidOperationException("Cleanup operation không tồn tại hoặc trạng thái đã thay đổi.");
        ct.ThrowIfCancellationRequested(); transaction.Commit(); return true;
    },ct);
}
