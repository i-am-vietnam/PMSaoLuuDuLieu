namespace SmartBackupMove.Core.Models;

public enum VersionDecision { ReuseExisting, CopyNew, Unchanged, CreateVersion, Conflict, KeepHistory, Blocked }
public sealed record BaselineEvidence(SourceMapping Mapping,ContentLocation Location,VerificationState DestinationState);
