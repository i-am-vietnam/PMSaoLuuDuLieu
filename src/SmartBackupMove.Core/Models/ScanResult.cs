using System.Collections.Immutable;

namespace SmartBackupMove.Core.Models;

public sealed record ScanResult(
    ImmutableArray<FileSnapshot> Files,
    ImmutableArray<string> Errors,
    ImmutableArray<string> Exclusions,
    bool IsComplete,
    FileIdentity RootIdentity)
{
    public ImmutableArray<string> Warnings { get; init; } = [];
    public ImmutableArray<CloudPlaceholderExclusion> CloudExclusions { get; init; } = [];
    public ImmutableArray<string> Directories { get; init; } = [];
}
