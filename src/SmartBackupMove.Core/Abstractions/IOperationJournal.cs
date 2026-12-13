using SmartBackupMove.Core.Models;

namespace SmartBackupMove.Core.Abstractions;

public interface IOperationJournal
{
    Task RecordPlannedAsync(JournalOperation operation, CancellationToken cancellationToken);
    Task TransitionAsync(Guid operationId, OperationState expected, OperationState next, CancellationToken cancellationToken, string? errorCode = null);
    Task RecordCleanupIntentAsync(CleanupOperation operation, CancellationToken cancellationToken);
    Task TransitionCleanupAsync(Guid operationId, OperationState expected, OperationState next, CancellationToken cancellationToken);
}
