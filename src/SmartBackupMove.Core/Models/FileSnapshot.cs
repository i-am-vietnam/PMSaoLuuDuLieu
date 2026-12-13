using System.Collections.Immutable;

namespace SmartBackupMove.Core.Models;

public sealed record FileIdentity(string VolumeId, string FileId);

public sealed record FileSnapshot(
    Guid RootId,
    string RelativePath,
    string VolumeId,
    string FileId,
    long Length,
    DateTimeOffset LastWriteUtc,
    FileAttributes Attributes,
    ContentKey? ContentKey,
    bool SupportedForMove)
{
    public ImmutableArray<string> MoveBlockReasons { get; init; } = [];
}
