using System.Collections.Immutable;
using SmartBackupMove.Core.Models;
using SmartBackupMove.Core.Planning;
using SmartBackupMove.Infrastructure.Planning;
using SmartBackupMove.Infrastructure.Reporting;
using SmartBackupMove.Infrastructure.Backup;
using SmartBackupMove.Infrastructure.Recovery;

namespace SmartBackupMove.WinForms;

public partial class MainForm : Form
{
    private List<string[]> displayRows = [];
    private CancellationTokenSource? scanCancellation;
    private int scanGeneration;
    private bool closePending;
    private readonly PlanViewState viewState = new();
    private PlanningResult? planningResult;
    private BackupExecutionResult? executionResult;
    private RecoveryReport? recoveryReport;

    public MainForm()
    {
        InitializeComponent();
        Shown+=async(_,_)=>await InspectDestinationAsync(showAlways:false);
    }

    private BackupRequest CurrentRequest() => new(sourceTextBox.Text, destinationTextBox.Text,
        backupRadio.Checked ? BackupMode.Backup : BackupMode.Move,
        includeTextBox.Text.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToImmutableArray());

    private void RequestChanged(object? sender, EventArgs e)
    {
        if (includeTextBox is null || backupRadio is null)
            return;
        viewState.RequestChanged(CurrentRequest());
        if (planningResult is not null && !viewState.IsCurrent)
        {
            planGrid.DefaultCellStyle.ForeColor = SystemColors.GrayText;
            statusLabel.Text = "Kế hoạch hết hiệu lực — đã đổi nguồn/đích/bộ lọc/chế độ; cần quét lại.";
        }
        RefreshButtons();
    }

    private async void ChooseRoot(bool isSource)
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = isSource ? "Chọn thư mục nguồn để xem trước" : "Chọn thư mục đích để xem trước",
            UseDescriptionForTitle = true, ShowNewFolderButton = false
        };
        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            (isSource ? sourceTextBox : destinationTextBox).Text = dialog.SelectedPath;
            if(!isSource) {recoveryReport=null; await InspectDestinationAsync(showAlways:false);}
        }
    }

    private async void StartRecovery(object? sender,EventArgs e) => await InspectDestinationAsync(showAlways:true);
    private bool CanCleanup() => MoveFeatures.MoveFeatureVerified && moveRadio.Checked && scanCancellation is null && recoveryReport?.BlocksBackup!=true &&
        executionResult is {IsComplete:true,ManifestDurable:true} && planningResult is not null &&
        planningResult.Plan.Request.SourceRoot==sourceTextBox.Text && planningResult.Plan.Request.DestinationRoot==destinationTextBox.Text &&
        planningResult.Plan.Request.Filters.SequenceEqual(CurrentRequest().Filters);
    private void StartCleanup(object? sender,EventArgs e)
    {
        if(!CanCleanup()) return;
        using var form=new CleanupForm(destinationTextBox.Text,executionResult!.JobId,planningResult!.Plan.PlanDigest);
        form.ShowDialog(this);viewState.Invalidate();executionResult=null;RefreshButtons();
    }
    private async Task InspectDestinationAsync(bool showAlways)
    {
        if(scanCancellation is not null || destinationTextBox.Text.Length==0) return;
        var destination=destinationTextBox.Text;
        await RunOperationAsync(async (ct,_)=>
        {
            statusLabel.Text="Đang chỉ kiểm tra công việc chưa hoàn tất…";
            recoveryReport=await new RecoveryService(destination).InspectAsync(ct);
            if(recoveryReport.BlocksBackup) statusLabel.Text="Kho cần đối soát; Sao lưu mới bị khóa. "+recoveryReport.Error;
        });
        if(IsDisposed || Disposing || closePending || recoveryReport is null) return;
        if(showAlways || recoveryReport.BlocksBackup)
        {
            using var form=new RecoveryForm(destination,recoveryReport); form.ShowDialog(this);
            viewState.Invalidate();
            await RunOperationAsync(async(ct,_)=>recoveryReport=await new RecoveryService(destination).InspectAsync(ct));
        }
        RefreshButtons();
    }

    private async void StartScan(object? sender, EventArgs e)
    {
        if (scanCancellation is not null)
            return;
        var request = CurrentRequest();
        executionResult=null;
        viewState.Invalidate();
        planGrid.DefaultCellStyle.ForeColor = SystemColors.GrayText;
        SetRows([]);
        await RunOperationAsync(async (ct, generation) =>
        {
            statusLabel.Text = "Đang kiểm tra root, quét và lập kế hoạch chỉ đọc…";
            var progress = new Progress<JobProgress>(value =>
            {
                if (IsDisposed || scanCancellation is null || generation != scanGeneration)
                    return;
                progressLabel.Text = $"{value.Phase} | File: {value.FilesCompleted:N0} | Byte đọc trong giai đoạn: {value.BytesRead:N0} | {value.CurrentRelativePath}";
            });
            var result = await new PlanningService().BuildAsync(request, ct, progress);
            ct.ThrowIfCancellationRequested();
            planningResult = result;
            viewState.Set(result.Plan);
            planGrid.DefaultCellStyle.ForeColor = SystemColors.ControlText;
            RenderPlan();
            var cloud = result.SourceScan.CloudExclusions.Length + result.DestinationScan.CloudExclusions.Length;
            var errors = result.SourceScan.Errors.Length + result.DestinationScan.Errors.Length;
            var exclusions = result.SourceScan.Exclusions.Length + result.DestinationScan.Exclusions.Length;
            noticeLabel.Text = cloud > 0
                ? $"Có {cloud:N0} mục placeholder cloud/offline CHƯA ĐƯỢC SAO LƯU. Kế hoạch không đầy đủ; không cho thực thi.\r\nCác mục cloud được liệt kê riêng trong bảng và báo cáo; không tự tải nội dung."
                : "Xem trước chỉ đọc — chưa ghi vào nguồn/đích. Bấm Sao lưu rồi xác nhận để bắt đầu chép qua staging và xác minh.\r\nMove và dọn nguồn chưa hỗ trợ. Đối chiếu xem trước chưa phải bản sao lưu bền vững.";
            if(result.Plan.Actions.Any(a=>a.Kind==ActionKind.Conflict))
                noticeLabel.Text="Đích đã bị sửa bên ngoài — cần quyết định. Giữ tất cả các bản; Sao lưu bị khóa.\r\nKhông tự giải quyết xung đột; hãy kiểm tra các đường dẫn trong bảng. Move và dọn nguồn vẫn khóa.";
            statusLabel.Text = $"{(result.Plan.ScanComplete ? "Đầy đủ" : "Không đầy đủ")} | Nguồn: {result.SourceScan.Files.Length:N0} | Đích: {result.DestinationScan.Files.Length:N0} | Lỗi: {errors} | Loại trừ: {exclusions} | Cloud chưa sao lưu: {cloud} | Bản trùng đích đã xác minh thêm: {result.Plan.Summary.ExistingDuplicateCopies}";
            var summary = result.Plan.Summary;
            progressLabel.Text = $"Byte nội dung mới cần chép: {summary.NewContentBytes:N0}\r\nByte đã đọc để xác minh: {summary.BytesReadForVerification:N0} | Byte đã có sẵn ở đích: {summary.ExistingContentBytes:N0}";
        });
    }

    private async void SaveReport(object? sender, EventArgs e)
    {
        if (scanCancellation is not null || !viewState.IsCurrent || planningResult is not { } result)
            return;
        using var dialog = new SaveFileDialog
        {
            Title = "Chọn tên báo cáo mới bên ngoài cây nguồn/đích", Filter = "Báo cáo JSON UTF-8|*.json|Báo cáo CSV UTF-8|*.csv",
            AddExtension = true, DefaultExt = "json", FileName = "ke-hoach-" + result.Plan.PlanId.ToString("N"), OverwritePrompt = false
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;
        await RunOperationAsync(async (ct, _) =>
        {
            await new PlanReportExporter().ExportAsync(result, dialog.FileName, ct);
            statusLabel.Text = "Đã lưu báo cáo UTF-8: " + dialog.FileName;
        });
    }

    private async void StartBackup(object? sender,EventArgs e)
    {
        if(!BackupAvailability.CanStart(planningResult?.Plan,viewState.IsCurrent,scanCancellation is not null,recoveryReport?.BlocksBackup==true)) return;
        var plan=planningResult!.Plan;
        var count=plan.Actions.Count(a=>a.Kind is ActionKind.CopyNew or ActionKind.KeepBothVersion);
        var sameVolume=plan.SourceRootIdentity.VolumeId==plan.DestinationRootIdentity.VolumeId
            ? "\r\nNguồn và đích cùng volume: bản sao không bảo vệ khi volume đó hỏng." : "";
        var confirmation=$"Nguồn: {plan.Request.SourceRoot}\r\nĐích: {plan.Request.DestinationRoot}\r\n"+
            $"Dự kiến tạo {count:N0} file mới, {plan.Summary.NewContentBytes:N0} byte nội dung mới.\r\n"+
            $"Tổng {plan.Actions.Length:N0} đường dẫn nguồn. File trùng sẽ được đối chiếu lại và ghi ánh xạ.\r\n"+
            "Nguồn được giữ nguyên. Sẽ mở/tạo kho .smartbackup ở đích sau xác nhận."+sameVolume;
        if(MessageBox.Show(this,confirmation,"Xác nhận Sao lưu",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes) return;
        viewState.Invalidate();
        await RunOperationAsync(async (ct,generation)=>
        {
            statusLabel.Text="Đang sao lưu và xác minh; nguồn chỉ đọc…";
            var progress=new Progress<JobProgress>(value=>
            {
                if(IsDisposed || scanCancellation is null || generation!=scanGeneration) return;
                progressLabel.Text=$"{value.Phase} | File: {value.FilesCompleted:N0} | Byte đã chép: {value.BytesCopied:N0} | {value.CurrentRelativePath}";
            });
            // Executor giữ kho bằng await using và DisposeAsync trên worker; Form không gọi Dispose đồng bộ.
            executionResult=await new BackupExecutor().ExecuteAsync(plan,progress,ct);
            RenderPlan();
            planGrid.DefaultCellStyle.ForeColor=SystemColors.ControlText;
            var mapped=executionResult.Files.Count(f=>f.State==OperationState.MappingCommitted);
            statusLabel.Text=executionResult.IsComplete
                ? $"Sao lưu hoàn tất: {mapped:N0} file có mapping; manifest đã công bố, đọc lại hợp lệ và ghi bền vững."
                : $"Job chưa hoàn tất: {mapped:N0} file đã commit mapping. {executionResult.Error}";
            noticeLabel.Text="Nguồn được giữ nguyên. Move và dọn nguồn tiếp tục khóa.\r\nKế hoạch đã dùng; cần quét lại trước lần sao lưu tiếp theo.";
        });
    }

    private async Task RunOperationAsync(Func<CancellationToken, int, Task> operation)
    {
        using var cancellation = new CancellationTokenSource();
        scanCancellation = cancellation;
        var generation = ++scanGeneration;
        SetBusy(true);
        try { await operation(cancellation.Token, generation); }
        catch (OperationCanceledException)
        {
            statusLabel.Text = "Đã hủy thao tác. Kế hoạch đang lập chưa đầy đủ; file báo cáo đang ghi có thể chưa hoàn tất.";
            if (!viewState.IsCurrent)
                planGrid.DefaultCellStyle.ForeColor = SystemColors.GrayText;
        }
        catch (Exception ex)
        {
            statusLabel.Text = "Thao tác thất bại: " + ex.Message;
            if (!closePending)
                MessageBox.Show(this, ex.Message, "Lỗi xem trước/báo cáo", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            scanCancellation = null;
            scanGeneration++;
            SetBusy(false);
            if (closePending) { closePending = false; Close(); }
        }
    }

    private void RenderPlan()
    {
        if (planningResult is not { } result)
            return;
        var selectedKind = actionFilter.SelectedIndex <= 0 ? (ActionKind?)null : (ActionKind)(actionFilter.SelectedIndex - 1);
        if(executionResult is { } execution)
        {
            var kinds=result.Plan.Actions.ToDictionary(a=>a.ActionId,a=>a.Kind);
            SetRows(execution.Files.Where(f=>selectedKind is null || kinds[f.ActionId]==selectedKind).Select(file=>new[]
            {
                Path.Combine(result.Plan.Request.SourceRoot,file.SourceRelativePath),
                file.TargetRelativePath is { } path ? Path.Combine(result.Plan.Request.DestinationRoot,path) : "—",
                file.State==OperationState.MappingCommitted ? "Đã commit ánh xạ sao lưu" : "Chưa sao lưu file này",
                file.Error ?? (execution.ManifestDurable ? "Manifest bền vững, đã đọc lại hợp lệ" : "Job chưa hoàn tất; xem lỗi manifest/journal"),
                file.State==OperationState.MappingCommitted ? "Bytes/hash khớp trong phiên sao lưu" : "Chưa đủ chứng cứ",
                "Bị khóa — chưa hỗ trợ dọn nguồn"
            }).ToList());
            return;
        }
        var rows = result.Plan.Actions.Where(a => selectedKind is null || a.Kind == selectedKind).Select(action => new[]
        {
            Path.Combine(result.Plan.Request.SourceRoot, action.Source.RelativePath),
            action.TargetRelativePath is { } target ? Path.Combine(result.Plan.Request.DestinationRoot, target) : "—",
            PlanText.Action(action.Kind), action.Reason, PlanText.Verification(action.Verification), "Chưa đủ điều kiện dọn nguồn"
        }).ToList();
        foreach (var (label, scan) in new[] { ("Nguồn", result.SourceScan), ("Đích", result.DestinationScan) })
        {
            foreach (var cloud in scan.CloudExclusions)
                rows.Add([label + ": " + cloud.RelativePath, "—", "Loại trừ placeholder cloud", cloud.Reason, "CHƯA ĐƯỢC SAO LƯU", "Bị khóa"]);
            foreach (var error in scan.Errors)
                rows.Add([label, "—", "Lỗi lượt quét", error, "Chưa đủ chứng cứ", "Bị khóa"]);
            foreach (var detail in scan.Exclusions.Concat(scan.Warnings))
                rows.Add([label, "—", "Chi tiết lượt quét", detail, "Chưa xác nhận sao lưu", "Bị khóa"]);
        }
        SetRows(rows);
    }

    private void SetRows(List<string[]> rows)
    {
        planGrid.RowCount = 0;
        displayRows = rows;
        planGrid.RowCount = rows.Count;
        planGrid.Invalidate();
    }

    private void RefreshButtons()
    {
        if (scanButton is null || exportButton is null)
            return;
        var busy = scanCancellation is not null;
        scanButton.Enabled = !busy && sourceTextBox.Text.Length > 0 && destinationTextBox.Text.Length > 0;
        exportButton.Enabled = !busy && viewState.IsCurrent && planningResult is not null;
        if(backupButton is not null) backupButton.Enabled=BackupAvailability.CanStart(planningResult?.Plan,viewState.IsCurrent,busy,recoveryReport?.BlocksBackup==true);
        if(recoveryButton is not null) recoveryButton.Enabled=!busy&&destinationTextBox.Text.Length>0;
        if(restoreButton is not null) restoreButton.Enabled=!busy;
          if(moveRadio is not null) moveRadio.Enabled=!busy&&MoveFeatures.MoveFeatureVerified;
          if(cleanupButton is not null) cleanupButton.Enabled=CanCleanup();
    }

    private void SetBusy(bool busy)
    {
        foreach (var button in chooseButtons) button.Enabled = !busy;
        includeTextBox.Enabled = !busy;
        backupRadio.Enabled = !busy;
        actionFilter.Enabled=!busy;
        cancelButton.Enabled = busy;
        RefreshButtons();
    }

    private void CloseDuringScan(object? sender, FormClosingEventArgs e)
    {
        if (scanCancellation is null) return;
        e.Cancel = true;
        closePending = true;
        scanCancellation.Cancel();
    }
}
