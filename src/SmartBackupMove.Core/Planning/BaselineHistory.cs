using SmartBackupMove.Core.Models;

namespace SmartBackupMove.Core.Planning;

public static class BaselineHistory
{
    public static SourceMapping? Latest(CatalogSnapshot snapshot,Guid sourceRootId,string relativePath) =>
        snapshot.Mappings.Where(m=>m.SourceRootId==sourceRootId && m.SourceRelativePath.Equals(relativePath,StringComparison.OrdinalIgnoreCase))
            .Join(snapshot.Jobs.Where(j=>j.ManifestDurable && j.Status==OperationState.BackupVerified),m=>m.JobId,j=>j.JobId,(mapping,job)=>(mapping,job))
            .OrderByDescending(x=>x.job.CatalogSequence).Select(x=>x.mapping).FirstOrDefault();
}
