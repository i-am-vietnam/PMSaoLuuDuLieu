using System.Collections.Immutable;

namespace SmartBackupMove.Core.Models;

public sealed record RestoreRequest(string ManifestPath,string RestoreRoot,string? SourceRelativePath=null,Guid? JobId=null);
public sealed record RestorePreviewFile(string SourceRelativePath,long Length,bool ContentAvailable,bool TargetExists,string? Error);
public sealed record RestorePreview(BackupManifest? Manifest,ImmutableArray<RestorePreviewFile> Files,ImmutableArray<string> OmittedSourcePaths,
    bool OmittedPathsKnown,bool CatalogNeedsReconciliation,ImmutableArray<string> Warnings,ImmutableArray<string> Errors)
{
    public bool CanRestore => Manifest is not null && Errors.IsEmpty;
    public long TotalBytes => Files.Sum(f=>f.Length);
    public bool FromIncompleteJob => Manifest is {IsPartial:true} or {ScanComplete:false} || Manifest?.Errors.IsEmpty==false;
    public string ScopeMessage => FromIncompleteJob ? "Khôi phục từ job chưa đầy đủ; không phải khôi phục toàn bộ nguồn." : "Khôi phục các đường dẫn được chọn trong manifest.";
}
public enum RestoreFileState { Restored,Failed,Cancelled }
public sealed record RestoreFileResult(string SourceRelativePath,RestoreFileState State,string? Error);
public sealed record RestoreStagingFile(string Path,FileIdentity Identity);
public sealed record RestoreStagingCleanupResult(string Path,bool Deleted,string? Error);
public sealed record RestoreResult(ImmutableArray<RestoreFileResult> Files,bool FromIncompleteJob,bool AllSelectedFilesRestored,bool IsComplete,
    ImmutableArray<string> OmittedSourcePaths,bool OmittedPathsKnown,ImmutableArray<string> Warnings,string? Error)
{
    public ImmutableArray<RestoreStagingFile> PendingStaging {get;init;}=[];
    public string ScopeMessage => FromIncompleteJob ? "Khôi phục từ job chưa đầy đủ; chỉ các file có trong manifest được khôi phục." : "Kết quả khôi phục các đường dẫn đã chọn.";
}
