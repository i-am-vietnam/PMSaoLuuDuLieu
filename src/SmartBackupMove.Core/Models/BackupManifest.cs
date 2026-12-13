using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace SmartBackupMove.Core.Models;

public sealed record ManifestMapping
{
    [JsonRequired] public required Guid MappingId { get; init; }
    [JsonRequired] public required string SourceRelativePath { get; init; }
    [JsonRequired] public required FileIdentity SourceIdentity { get; init; }
    [JsonRequired] public required ContentKey ContentKey { get; init; }
    [JsonRequired] public required string DestinationRelativePath { get; init; }
    [JsonRequired] public required VerificationState Verification { get; init; }
    [JsonRequired] public required string OriginalMetadata { get; init; }
}

public sealed record BackupManifest
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public ImmutableArray<string>? OmittedSourceRelativePaths {get;init;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public bool IsPartial {get;init;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public Guid? PublicationId {get;init;}
    [JsonRequired] public required int SchemaVersion { get; init; }
    [JsonRequired] public required Guid JobId { get; init; }
    [JsonRequired] public required Guid PlanId { get; init; }
    [JsonRequired] public required string PlanDigest { get; init; }
    [JsonRequired] public required CatalogRoot SourceRoot { get; init; }
    [JsonRequired] public required CatalogRoot DestinationRoot { get; init; }
    [JsonRequired] public required BackupMode Mode { get; init; }
    [JsonRequired] public required DateTimeOffset CreatedUtc { get; init; }
    [JsonRequired] public required bool ScanComplete { get; init; }
    [JsonRequired] public required ImmutableArray<ManifestMapping> Mappings { get; init; }
    [JsonRequired] public required ImmutableArray<string> Errors { get; init; }
}
