using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using SmartBackupMove.Core.Models;
using SmartBackupMove.Infrastructure.Backup;
using SmartBackupMove.Infrastructure.FileSystem;
using SmartBackupMove.Infrastructure.Planning;
using SmartBackupMove.Infrastructure.Recovery;
using SmartBackupMove.Infrastructure.Restore;
using SmartBackupMove.Performance;

// Không nhận đường dẫn nguồn/đích: mọi I/O dữ liệu chỉ ở fixture tự tạo có marker.
var files = IntOption("--files", 100_000);
var distinct = IntOption("--distinct", 100);
var largeBytes = LongOption("--large-bytes", 4L * 1024 * 1024 * 1024);
var minutes = IntOption("--timeout-minutes", 120);
var output = Path.GetFullPath(StringOption("--output") ?? Path.Combine("artifacts", "performance", DateTime.UtcNow.ToString("yyyyMMddTHHmmss") + "-" + Guid.NewGuid().ToString("N") + ".jsonl"));
Directory.CreateDirectory(Path.GetDirectoryName(output)!);
await using var outputStream = new FileStream(output, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
await using var writer = new StreamWriter(outputStream);
using var cancellation = new CancellationTokenSource(TimeSpan.FromMinutes(minutes));
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancellation.Cancel(); };
using var fixture = PerformanceFixture.Create();
var drive = new DriveInfo(Path.GetPathRoot(fixture.Root)!);
var includeLarge = PerformanceFixture.CanIncludeLargeFile(drive.AvailableFreeSpace, files, largeBytes);
await Record(new { Type = "configuration", StartedUtc = DateTimeOffset.UtcNow, Files = files, DistinctSmallContents = distinct,
    RequestedLargeBytes = largeBytes, ActualLargeBytes = includeLarge ? largeBytes : 0,
    LargeFileDecision = includeLarge ? "Đủ dự trữ cho nguồn/backup/restore" : "Bỏ file lớn vì thiếu dự trữ dung lượng",
    FixtureRoot = fixture.Root, Output = output, TimeoutMinutes = minutes,
    OS = RuntimeInformation.OSDescription, Architecture = RuntimeInformation.ProcessArchitecture.ToString(), Runtime = RuntimeInformation.FrameworkDescription,
    Processor = Environment.GetEnvironmentVariable("PROCESSOR_IDENTIFIER"), LogicalProcessors = Environment.ProcessorCount,
    AvailableMemoryBytes = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes, drive.DriveFormat, drive.TotalSize, drive.AvailableFreeSpace,
    BuildConfiguration = BuildConfiguration(), StorageScope = "Nguồn/đích/restore cùng volume; không chạy Move", CachePolicy = "Không xóa OS cache; lần chạy duy nhất" });
try
{
    await Measure("generate", async () => { await fixture.GenerateAsync(files, distinct, includeLarge ? largeBytes : 0, cancellation.Token); return new { SmallFiles = files, LargeFiles = includeLarge && largeBytes > 0 ? 1 : 0 }; });
    var source = await Measure("scan-source", () => new FileScanner().ScanAsync(fixture.Source, cancellation.Token, new CounterProgress()));
    var destination = await Measure("scan-destination", () => new FileScanner().ScanAsync(fixture.Destination, cancellation.Token, new CounterProgress()));
    if (!source.IsComplete || !destination.IsComplete) throw new IOException(string.Join("; ", source.Errors.Concat(destination.Errors)));
    var plan = await Measure("plan", () => new PlanningService().BuildFromScansAsync(new(fixture.Source, fixture.Destination, BackupMode.Backup, []), source, destination, cancellation.Token, new CounterProgress()));
    await Record(new { Type = "plan-summary", Files = source.Files.Length, SourceLogicalBytes = source.Files.Sum(f => f.Length), Actions = plan.Plan.Actions.Length, plan.Plan.IsExecutable, plan.Plan.Summary });
    if (!plan.Plan.IsExecutable) throw new IOException("Kế hoạch benchmark không hợp lệ.");
    var backup = await Measure("backup", () => new BackupExecutor().ExecuteAsync(plan.Plan, new CounterProgress(), cancellation.Token));
    var lengths = source.Files.ToDictionary(f => f.RelativePath, f => f.Length, StringComparer.Ordinal);
    await Record(new { Type = "backup-result", backup.JobId, backup.IsComplete, backup.ManifestDurable, Files = backup.Files.Length,
        NewContentLogicalBytes = backup.Files.Where(f => f.CreatedNewFile).Sum(f => lengths[f.SourceRelativePath]), backup.Error });
    if (!backup.IsComplete) throw new IOException(backup.Error ?? "Backup chưa đầy đủ.");
    var inspection = await Measure("recovery-inspect", () => new RecoveryService(fixture.Destination).InspectAsync(cancellation.Token));
    await Record(new { Type = "recovery-result", Items = inspection.Items.Length, inspection.BlocksBackup, inspection.Error });
    if (inspection.BlocksBackup) throw new IOException(inspection.Error ?? "Recovery chặn job.");
    var manifest = Path.Combine(fixture.Destination, ".smartbackup", "manifests", backup.JobId + ".json");
    var restore = await Measure("restore", () => new RestoreService().RestoreAsync(new(manifest, Path.Combine(fixture.Root, "restored")), new CounterProgress(), cancellation.Token));
    await Record(new { Type = "restore-result", restore.IsComplete, restore.AllSelectedFilesRestored, Files = restore.Files.Length,
        RestoredLogicalBytes = restore.Files.Where(f => f.State == RestoreFileState.Restored).Sum(f => lengths[f.SourceRelativePath]), restore.Error });
    if (!restore.IsComplete) throw new IOException(restore.Error ?? "Restore chưa đầy đủ.");
    await Record(new { Type = "completed", CompletedUtc = DateTimeOffset.UtcNow });
}
catch (Exception ex)
{
    await Record(new { Type = "failed-or-cancelled", Error = ex.ToString(), Cancelled = cancellation.IsCancellationRequested });
    Environment.ExitCode = 1;
}
Console.WriteLine("Kết quả: " + output);

async Task<T> Measure<T>(string phase, Func<Task<T>> action)
{
    CounterProgress.Reset(phase);
    var watch = Stopwatch.StartNew();
    var allocated = GC.GetTotalAllocatedBytes();
    using var sampling = new CancellationTokenSource();
    long peakManaged = GC.GetTotalMemory(false), peakWorking = Environment.WorkingSet;
    var sampler = Task.Run(async () =>
    {
        try { while (true) { peakManaged = Math.Max(peakManaged, GC.GetTotalMemory(false)); peakWorking = Math.Max(peakWorking, Environment.WorkingSet); await Task.Delay(250, sampling.Token); } }
        catch (OperationCanceledException) when (sampling.IsCancellationRequested) { }
    });
    var succeeded = false;
    try { var value = await action(); succeeded = true; return value; }
    finally
    {
        sampling.Cancel(); await sampler;
        using var process = Process.GetCurrentProcess();
        await Record(new { Type = "measurement", Phase = phase, Succeeded = succeeded, ElapsedSeconds = watch.Elapsed.TotalSeconds,
            PeakSampledManagedBytes = Math.Max(peakManaged, GC.GetTotalMemory(false)), PeakSampledWorkingSetBytes = Math.Max(peakWorking, Environment.WorkingSet),
            ProcessLifetimePeakWorkingSetBytes = process.PeakWorkingSet64, AllocatedBytes = GC.GetTotalAllocatedBytes() - allocated,
            Progress = CounterProgress.Latest });
    }
}
async Task Record<T>(T value) { var line = JsonSerializer.Serialize(value); await writer.WriteLineAsync(line); await writer.FlushAsync(); Console.WriteLine(line); }
string? StringOption(string key) { var index = Array.IndexOf(args, key); return index < 0 ? null : index + 1 < args.Length ? args[index + 1] : throw new ArgumentException("Thiếu giá trị " + key); }
int IntOption(string key, int fallback) => checked((int)LongOption(key, fallback));
long LongOption(string key, long fallback) => StringOption(key) is { } value ? long.Parse(value, System.Globalization.CultureInfo.InvariantCulture) : fallback;
static string BuildConfiguration()
{
#if DEBUG
    return "Debug";
#else
    return "Release";
#endif
}

sealed class CounterProgress : IProgress<JobProgress>
{
    private static readonly object Gate = new();
    private static string phase = "";
    private static long lastOutput;
    public static JobProgress? Latest { get; private set; }
    public static void Reset(string value) { lock (Gate) { phase = value; lastOutput = 0; Latest = null; } }
    public void Report(JobProgress value)
    {
        lock (Gate)
        {
            Latest = value;
            var now = Environment.TickCount64;
            if (now - lastOutput < 10_000) return;
            lastOutput = now;
            Console.WriteLine(JsonSerializer.Serialize(new { Type = "progress", Phase = phase, Progress = value }));
        }
    }
}
