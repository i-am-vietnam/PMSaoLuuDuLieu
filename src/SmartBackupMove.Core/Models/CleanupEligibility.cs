using System.Collections.Immutable;

namespace SmartBackupMove.Core.Models;

public sealed record CleanupEligibility(
    Guid MappingId,
    bool Eligible,
    ImmutableArray<string> Reasons,
    bool RequiresFreshVerification);
