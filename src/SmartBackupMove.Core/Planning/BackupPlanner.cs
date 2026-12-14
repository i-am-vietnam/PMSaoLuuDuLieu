using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SmartBackupMove.Core.Models;

namespace SmartBackupMove.Core.Planning;

public sealed class BackupPlanner(DateTimeOffset createdUtc, Guid planId)
{
    public BackupPlan Build(BackupRequest request, ScanResult source, ScanResult destination, PlanningEvidence? evidence = null)
    {
        var sources = source.Files.Where(f => PathFilter.Includes(f.RelativePath, request.Filters)).OrderBy(f => f.RelativePath, StringComparer.Ordinal).ToArray();
        var destinations = destination.Files.OrderBy(f => f.RelativePath, StringComparer.Ordinal).ToArray();
        var scanComplete = source.IsComplete && destination.IsComplete && source.Errors.IsEmpty && destination.Errors.IsEmpty &&
            source.CloudExclusions.IsEmpty && destination.CloudExclusions.IsEmpty;
        var comparisons = (evidence?.Comparisons ?? []).OrderBy(c => c.Source.RelativePath, StringComparer.Ordinal)
            .ThenBy(c => c.TargetIsSource).ThenBy(c => c.Target.RelativePath, StringComparer.Ordinal).ToImmutableArray();
        var checksBySource = comparisons.GroupBy(c => c.Source.RelativePath).ToDictionary(g => g.Key, g => g.ToImmutableArray());
        var blockedReason = "Lượt quét chưa đầy đủ; cần quét lại trước khi thực thi.";
        var occupied = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (scanComplete)
        {
            try
            {
                foreach (var file in destinations)
                    occupied.Add(ConflictPolicy.NormalizeRelativePath(file.RelativePath));
            }
            catch (ArgumentException)
            {
                scanComplete = false;
                blockedReason = "Snapshot đích có đường dẫn không hợp lệ; cần quét lại trước khi thực thi.";
            }
        }
        var directories = occupied.SelectMany(Parents).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var directory in destination.Directories)
        {
            try { directories.Add(ConflictPolicy.NormalizeRelativePath(directory)); }
            catch (ArgumentException) { scanComplete = false; blockedReason = "Snapshot có đường dẫn thư mục đích không hợp lệ; cần quét lại."; }
        }
        var candidates = destinations.Where(f => f.ContentKey is not null && f.ContentKey.Length == f.Length && !ContentLocationPolicy.IsStaging(f.RelativePath))
            .GroupBy(f => f.ContentKey!).ToDictionary(g => g.Key, g => g.ToArray());
        var primaries = new Dictionary<ContentKey, List<PlannedFileAction>>();
        var baselines=evidence?.Baselines ?? [];
        var actions = ImmutableArray.CreateBuilder<PlannedFileAction>();

        foreach (var file in sources)
        {
            var baseline=baselines.SingleOrDefault(b=>b.Mapping.SourceRelativePath.Equals(file.RelativePath,StringComparison.OrdinalIgnoreCase));
            var actionId = StableId(actions.Count);
            var checks = checksBySource.TryGetValue(file.RelativePath, out var foundChecks) ? foundChecks.Where(c => c.Source == file).ToImmutableArray() : [];
            var verification = checks.Any(c => c.State == VerificationState.Mismatch) ? VerificationState.Mismatch :
                checks.Any(c => c.State == VerificationState.Missing) ? VerificationState.Missing : VerificationState.Unverified;
            if (!scanComplete)
            {
                Add(ActionKind.Blocked, null, blockedReason);
                continue;
            }
            if (file.ContentKey is not { } key || key.Length != file.Length)
            {
                Add(ActionKind.Blocked, null, "Thiếu ContentKey hợp lệ cho toàn bộ nội dung nguồn.");
                continue;
            }
            string path;
            try { path = ConflictPolicy.NormalizeRelativePath(file.RelativePath); }
            catch (ArgumentException)
            {
                Add(ActionKind.Blocked, null, "Đường dẫn nguồn tương đối không hợp lệ.");
                continue;
            }
            var decision=ConflictPolicy.Evaluate(baseline?.Mapping,key,baseline?.DestinationState ?? VerificationState.Unverified,false);
            if(decision is VersionDecision.Conflict or VersionDecision.Blocked)
            {
                Add(decision==VersionDecision.Conflict ? ActionKind.Conflict : ActionKind.Blocked,baseline?.Location.DestinationRelativePath,
                    decision==VersionDecision.Conflict ? "Đích đã bị sửa bên ngoài — cần quyết định; giữ tất cả, không tự thay thế." : "Không đủ chứng cứ của bản đích baseline; cần đối soát, giữ nguồn.");
                continue;
            }
            var candidate = candidates.TryGetValue(key, out var locations) ? locations.FirstOrDefault(location =>
                checks.Any(c => !c.TargetIsSource && c.Target == location && c.State == VerificationState.BytesEqual)) : null;
            if (candidate is not null)
            {
                verification = VerificationState.BytesEqual;
                Add(ActionKind.ReuseExisting, ConflictPolicy.NormalizeRelativePath(candidate.RelativePath),
                    "Nội dung đã có trong cây đích; đã đối chiếu bytes trong phiên xem trước, chưa commit ánh xạ.");
                continue;
            }
            var primary = primaries.TryGetValue(key, out var planned) ? planned.FirstOrDefault(action =>
                checks.Any(c => c.TargetIsSource && c.Target == action.Source && c.State == VerificationState.BytesEqual)) : null;
            if (primary is not null)
            {
                verification = VerificationState.BytesEqual;
                Add(ActionKind.ReusePlanned, primary.TargetRelativePath,
                    "Chờ bản chính commit và xác minh; chưa được xem là đã sao lưu.", primary.ActionId);
                continue;
            }
            if (Parents(path).Any(occupied.Contains))
            {
                Add(ActionKind.Blocked, null, "Một file đích đang chiếm đường dẫn thư mục cha.");
                continue;
            }
            var kind = ActionKind.CopyNew;
            var target = path;
            if (decision==VersionDecision.CreateVersion || occupied.Contains(target) || directories.Contains(target))
            {
                kind = ActionKind.KeepBothVersion;
                var attempt = 0;
                try
                {
                    do { target = ConflictPolicy.CreateVersionPath(path, key, createdUtc, actionId, attempt++); }
                    while (occupied.Contains(target) || directories.Contains(target));
                }
                catch (ArgumentException)
                {
                    Add(ActionKind.Blocked, null, "Không tạo được tên phiên bản hợp lệ; giữ nguyên dữ liệu.");
                    continue;
                }
            }
            Add(kind, target, kind == ActionKind.CopyNew ? "Nội dung mới; dự kiến sao lưu theo đường dẫn nguồn." :
                "Đường dẫn đã bị chiếm; giữ cả hai phiên bản, không ghi đè.");
            if (!primaries.TryGetValue(key, out var primariesForKey))
                primaries[key] = primariesForKey = [];
            primariesForKey.Add(actions[^1]);
            occupied.Add(target);
            directories.UnionWith(Parents(target));

            void Add(ActionKind actionKind, string? targetPath, string reason, Guid? dependency = null) =>
                actions.Add(new(actionId, file, actionKind, targetPath, null, dependency, reason)
                { Verification = verification, CandidateChecks = checks, PreviousMappingId=baseline?.Mapping.MappingId });
        }

        var result = actions.ToImmutable();
        var summary = new PlanSummary(result.Where(a => a.Kind is ActionKind.CopyNew or ActionKind.KeepBothVersion).Sum(a => a.Source.Length),
            evidence?.BytesRead ?? 0, result.Where(a => a.Kind == ActionKind.ReuseExisting).Sum(a => a.Source.Length), evidence?.ExistingDuplicateCopies ?? 0)
            {PossibleDuplicateCopies=evidence?.PossibleDuplicatePaths.Length??0};
        var digestData = new
        {
            PlanId = planId,
            CreatedUtc = createdUtc.ToUniversalTime(),
            Request = request,
            Source = CanonicalScan(source, sources),
            Destination = CanonicalScan(destination, destinations),
            Actions = result,
            ScanComplete = scanComplete,
            Summary = summary
            ,Baselines=baselines.OrderBy(b=>b.Mapping.SourceRelativePath,StringComparer.Ordinal).ToArray()
        };
        var digest = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(digestData)));
        return new(planId, digest, request, result, scanComplete, createdUtc.ToUniversalTime())
        { Summary = summary, SourceRootIdentity=source.RootIdentity, DestinationRootIdentity=destination.RootIdentity, Baselines=baselines,PossibleDuplicatePaths=evidence?.PossibleDuplicatePaths??[] };
    }

    private Guid StableId(int index) => new(SHA256.HashData(Encoding.UTF8.GetBytes(
        planId.ToString("N") + ":" + index.ToString(CultureInfo.InvariantCulture))).AsSpan(0, 16));

    private static object CanonicalScan(ScanResult scan, FileSnapshot[] files) => new
    {
        scan.RootIdentity, scan.IsComplete, Files = files,
        Errors = scan.Errors.Order(StringComparer.Ordinal).ToArray(),
        Exclusions = scan.Exclusions.Order(StringComparer.Ordinal).ToArray(),
        Warnings = scan.Warnings.Order(StringComparer.Ordinal).ToArray(),
        CloudExclusions = scan.CloudExclusions.OrderBy(c => c.RelativePath, StringComparer.Ordinal).ToArray(),
        Directories = scan.Directories.Order(StringComparer.Ordinal).ToArray()
    };

    private static IEnumerable<string> Parents(string path)
    {
        for (var i = path.IndexOf('\\'); i >= 0; i = path.IndexOf('\\', i + 1))
            yield return path[..i];
    }
}
