using System.Collections.Immutable;

namespace SmartBackupMove.Core.Models;

public sealed record PathGuardResult(
    string SourceRoot, string DestinationRoot,
    FileIdentity? SourceIdentity, FileIdentity? DestinationIdentity,
    ImmutableArray<string> Errors)
{
    public bool IsValid => Errors.IsEmpty;
}
