using System.Text;
using System.Text.Json;
using SmartBackupMove.Core.Models;
using SmartBackupMove.Core.Planning;
using SmartBackupMove.Infrastructure.FileSystem;
using SmartBackupMove.Infrastructure.Planning;
using SmartBackupMove.Infrastructure.Windows;

namespace SmartBackupMove.Infrastructure.Reporting;

public sealed class PlanReportExporter
{
    public Task ExportAsync(PlanningResult result, string outputPath, CancellationToken cancellationToken) => Task.Run(async () =>
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrEmpty(result.SourceScan.RootIdentity.VolumeId) || string.IsNullOrEmpty(result.SourceScan.RootIdentity.FileId) ||
            string.IsNullOrEmpty(result.DestinationScan.RootIdentity.VolumeId) || string.IsNullOrEmpty(result.DestinationScan.RootIdentity.FileId))
            throw new IOException("Thiếu định danh root; không thể chứng minh nơi lưu nằm ngoài nguồn/đích. Hãy chọn root hợp lệ và quét lại.");
        outputPath = WindowsPathGuard.Normalize(outputPath);
        var source = WindowsPathGuard.Normalize(result.Plan.Request.SourceRoot);
        var destination = WindowsPathGuard.Normalize(result.Plan.Request.DestinationRoot);
        if (WindowsPathGuard.IsWithin(outputPath, source) || WindowsPathGuard.IsWithin(outputPath, destination))
            throw new IOException("Báo cáo phải nằm ngoài cây nguồn và đích.");
        var format = Path.GetExtension(outputPath).ToLowerInvariant();
        if (format is not (".csv" or ".json"))
            throw new ArgumentException("Chọn file báo cáo .csv hoặc .json.", nameof(outputPath));
        using var sourceLease = DirectoryReadLease.Acquire(source, cancellationToken);
        using var destinationLease = DirectoryReadLease.Acquire(destination, cancellationToken);
        if (NativeMethods.GetInfo(sourceLease.RootHandle, source).Identity != result.SourceScan.RootIdentity ||
            NativeMethods.GetInfo(destinationLease.RootHandle, destination).Identity != result.DestinationScan.RootIdentity)
            throw new IOException("Định danh root đã thay đổi; cần quét lại trước khi lưu báo cáo.");
        using var lease = DirectoryReadLease.Acquire(Path.GetDirectoryName(outputPath)!, cancellationToken);
        if (lease.ContainsIdentity(result.SourceScan.RootIdentity) || lease.ContainsIdentity(result.DestinationScan.RootIdentity))
            throw new IOException("Thư mục báo cáo là alias hoặc nằm trong root nguồn/đích đã quét.");
        await using var output = new FileStream(outputPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 64 * 1024, FileOptions.Asynchronous);
        if (format == ".json")
            await JsonSerializer.SerializeAsync(output, result, new JsonSerializerOptions { WriteIndented = true }, cancellationToken).ConfigureAwait(false);
        else
        {
            await using var writer = new StreamWriter(output, new UTF8Encoding(true), 64 * 1024, leaveOpen: true);
            await writer.WriteLineAsync("Nguồn,Bản đích thực tế,Hành động,Lý do,Xác minh,Dọn nguồn,PlanId,PlanDigest".AsMemory(), cancellationToken).ConfigureAwait(false);
            foreach (var row in Rows(result))
            {
                cancellationToken.ThrowIfCancellationRequested();
                await writer.WriteLineAsync(string.Join(',', row.Select(CsvCell)).AsMemory(), cancellationToken).ConfigureAwait(false);
            }
            await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        await output.FlushAsync(cancellationToken).ConfigureAwait(false);
    }, cancellationToken);

    internal static string CsvCell(string value)
    {
        var trimmed = value.TrimStart(' ', '\t', '\r', '\n');
        if (trimmed.Length > 0 && "=+-@".Contains(trimmed[0]))
            value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }

    private static IEnumerable<string[]> Rows(PlanningResult result)
    {
        var plan = result.Plan;
        foreach(var path in plan.PossibleDuplicatePaths)
            yield return [path,"","Có thể trùng (chưa đối chiếu bytes)","Cùng ContentKey; chưa là bằng chứng tái sử dụng", "Chưa đối chiếu bytes","Không cấp quyền dọn nguồn",plan.PlanId.ToString(),plan.PlanDigest];
        foreach (var action in plan.Actions)
            yield return [Path.Combine(plan.Request.SourceRoot, action.Source.RelativePath), action.TargetRelativePath ?? "",
                PlanText.Action(action.Kind), action.Reason, PlanText.Verification(action.Verification), "Chưa đủ điều kiện dọn nguồn",
                plan.PlanId.ToString(), plan.PlanDigest];
        foreach (var (label, scan) in new[] { ("Nguồn", result.SourceScan), ("Đích", result.DestinationScan) })
        {
            foreach (var cloud in scan.CloudExclusions)
                yield return [label + ": " + cloud.RelativePath, "", "Loại trừ placeholder cloud", cloud.Reason, "Chưa được sao lưu", "Bị khóa", plan.PlanId.ToString(), plan.PlanDigest];
            foreach (var error in scan.Errors.Concat(scan.Warnings).Concat(scan.Exclusions))
                yield return [label, "", "Chi tiết lượt quét", error, "", "Bị khóa", plan.PlanId.ToString(), plan.PlanDigest];
        }
        yield return ["Tóm tắt", "", "Byte nội dung mới cần chép", plan.Summary.NewContentBytes.ToString(System.Globalization.CultureInfo.InvariantCulture), "", "", "", ""];
        yield return ["Tóm tắt", "", "Byte đã đọc để xác minh", plan.Summary.BytesReadForVerification.ToString(System.Globalization.CultureInfo.InvariantCulture), "", "", "", ""];
        yield return ["Tóm tắt", "", "Byte đã có sẵn ở đích", plan.Summary.ExistingContentBytes.ToString(System.Globalization.CultureInfo.InvariantCulture), "", "", "", ""];
    }
}
