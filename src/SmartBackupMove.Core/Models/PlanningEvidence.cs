using System.Collections.Immutable;

namespace SmartBackupMove.Core.Models;

public enum VerificationState { Unverified, BytesEqual, Mismatch, Missing }

// Bằng chứng xem trước gắn snapshot, không phải token hoặc quyền dọn nguồn.
public sealed record ByteComparison(FileSnapshot Source, FileSnapshot Target, bool TargetIsSource,
    VerificationState State, string? Error = null);

public sealed record PlanningEvidence(ImmutableArray<ByteComparison> Comparisons,
    long BytesRead, int ExistingDuplicateCopies)
{ public ImmutableArray<BaselineEvidence> Baselines {get;init;}=[]; public ImmutableArray<string> PossibleDuplicatePaths {get;init;}=[]; }

public sealed record PlanSummary(long NewContentBytes, long BytesReadForVerification,
    long ExistingContentBytes, int ExistingDuplicateCopies)
{public int PossibleDuplicateCopies {get;init;}}
