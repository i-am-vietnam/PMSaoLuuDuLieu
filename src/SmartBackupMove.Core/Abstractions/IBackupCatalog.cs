using SmartBackupMove.Core.Models;

namespace SmartBackupMove.Core.Abstractions;

public interface IBackupCatalog
{
    Task CreateJobAsync(CatalogRoot source, CatalogRoot destination, CatalogJob job, CancellationToken cancellationToken);
    Task CommitMappingAsync(ContentLocation location, SourceMapping mapping, Guid operationId, CancellationToken cancellationToken);
    Task<CatalogSnapshot> ReadAsync(CancellationToken cancellationToken);
}
