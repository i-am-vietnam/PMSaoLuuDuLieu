using System.Collections.Immutable;

namespace SmartBackupMove.Core.Models;

public sealed record BackupRequest(
    string SourceRoot,
    string DestinationRoot,
    BackupMode Mode,
    ImmutableArray<string> Filters);
