using SmartBackupMove.Core.Models;
using SmartBackupMove.Infrastructure.Restore;

namespace SmartBackupMove.WinForms;

internal sealed class RestoreForm : Form
{
    private readonly TextBox manifest=new(){Dock=DockStyle.Fill};
    private readonly TextBox root=new(){Dock=DockStyle.Fill};
    private readonly TextBox filter=new(){Dock=DockStyle.Fill,PlaceholderText="Để trống: tất cả mapping; hoặc đường dẫn một file/cây con"};
    private readonly TextBox details=new(){Dock=DockStyle.Fill,Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Both};
    private readonly DataGridView grid=new(){Dock=DockStyle.Fill,ReadOnly=true,VirtualMode=true,AllowUserToAddRows=false,AllowUserToDeleteRows=false,RowHeadersVisible=false,AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill};
    private Func<int,int,object?> cellValue=(_,_)=>null;
    private readonly Label status=new(){Dock=DockStyle.Fill};
    private readonly Button previewButton=new(){Text="Xem trước khôi phục",AutoSize=true};
    private readonly Button restoreButton=new(){Text="Khôi phục",AutoSize=true,Enabled=false};
    private readonly Button cancelButton=new(){Text="Hủy",AutoSize=true,Enabled=false};
    private readonly Button cleanupButton=new(){Text="Dọn staging đã chọn…",AutoSize=true,Enabled=false};
    private readonly RestoreService service=new();
    private readonly List<RestoreStagingFile> pendingStaging=[];
    private readonly List<Control> inputs=[];
    private CancellationTokenSource? cancellation;
    private RestorePreview? preview;
    private bool closePending;
    private long operationGeneration;

    internal RestoreForm()
    {
        Text="Khôi phục từ manifest"; Size=new(1120,720); StartPosition=FormStartPosition.CenterParent;
        var layout=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new(10),RowCount=5,ColumnCount=1};
        foreach(var height in new[]{110,45,0,155,70}) layout.RowStyles.Add(new(height==0 ? SizeType.Percent : SizeType.Absolute,height==0 ? 100 : height));
        var fields=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=3,RowCount=3};
        fields.ColumnStyles.Add(new(SizeType.Absolute,125)); fields.ColumnStyles.Add(new(SizeType.Percent,100)); fields.ColumnStyles.Add(new(SizeType.Absolute,110));
        var chooseManifest=new Button{Text="Chọn manifest",Dock=DockStyle.Fill};
        var chooseRoot=new Button{Text="Chọn thư mục",Dock=DockStyle.Fill};
        foreach(var (label,control,row) in new[]{("Manifest:",manifest,0),("Thư mục phục hồi:",root,1),("File / cây con:",filter,2)})
        {fields.Controls.Add(new Label{Text=label,AutoSize=true},0,row); fields.Controls.Add(control,1,row); inputs.Add(control); control.TextChanged+=(_,_)=>InvalidatePreview();}
        fields.Controls.Add(chooseManifest,2,0); fields.Controls.Add(chooseRoot,2,1); inputs.AddRange([chooseManifest,chooseRoot]);
        chooseManifest.Click+=(_,_)=>{using var dialog=new OpenFileDialog{Title="Chọn manifest đầy đủ hoặc manifest phần",Filter="Manifest JSON|*.json",CheckFileExists=true}; if(dialog.ShowDialog(this)==DialogResult.OK) manifest.Text=dialog.FileName;};
        chooseRoot.Click+=(_,_)=>{using var dialog=new FolderBrowserDialog{Description="Chọn thư mục trống riêng để khôi phục",UseDescriptionForTitle=true,ShowNewFolderButton=true}; if(dialog.ShowDialog(this)==DialogResult.OK) root.Text=dialog.SelectedPath;};
        foreach(var title in new[]{"Đường dẫn nguồn","Byte","Kết quả / hiện trạng"}) grid.Columns.Add(title,title);
        foreach(DataGridViewColumn column in grid.Columns) column.SortMode=DataGridViewColumnSortMode.NotSortable;
        grid.CellValueNeeded+=(_,e)=>e.Value=cellValue(e.RowIndex,e.ColumnIndex);
        layout.Controls.Add(fields,0,0); layout.Controls.Add(status,0,1); layout.Controls.Add(grid,0,2); layout.Controls.Add(details,0,3);
        var buttons=new FlowLayoutPanel{Dock=DockStyle.Fill}; buttons.Controls.AddRange([previewButton,restoreButton,cancelButton,cleanupButton]); layout.Controls.Add(buttons,0,4); Controls.Add(layout);
        previewButton.Click+=async(_,_)=>await RunAsync(async ct=>
        {
            preview=await service.PreviewAsync(Request(),ct);
            ShowPreviewRows(preview);
            status.Text=$"{preview.ScopeMessage} {preview.Files.Length:N0} file; {preview.TotalBytes:N0} byte; thiếu nội dung: {preview.Files.Count(f=>!f.ContentAvailable)}; xung đột: {preview.Files.Count(f=>f.TargetExists)}.";
            ShowDetails(preview.OmittedSourcePaths,preview.OmittedPathsKnown,preview.Warnings.Concat(preview.Errors));
        });
        restoreButton.Click+=async(_,_)=>
        {
            if(preview?.CanRestore!=true) return;
            var request=Request();
            if(MessageBox.Show(this,$"{preview.ScopeMessage}\r\nPhục hồi {preview.Files.Length:N0} file vào:\r\n{request.RestoreRoot}\r\nMọi file nhận phải mới; không ghi đè. Các mục thiếu được báo lỗi riêng.","Xác nhận khôi phục",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes) return;
            await RunAsync(async ct=>
            {
                var generation=operationGeneration;
                var progressClock=System.Diagnostics.Stopwatch.StartNew();long lastProgress=-100;
                var progress=new Progress<JobProgress>(p=>
                {
                    if(IsDisposed || cancellation is null || generation!=operationGeneration) return;
                    if(progressClock.ElapsedMilliseconds-lastProgress<100) return;
                    lastProgress=progressClock.ElapsedMilliseconds;
                    status.Text=$"{p.Phase}: {p.FilesCompleted}/{p.FilesTotal} — {p.CurrentRelativePath}";
                });
                var result=await service.RestoreAsync(request,progress,ct);
                pendingStaging.Clear();pendingStaging.AddRange(result.PendingStaging);
                preview=null;ShowResultRows(result);
                status.Text=result.ScopeMessage+" "+(result.AllSelectedFilesRestored ? "Các file đã chọn đều xác minh đạt." : "Còn file chưa phục hồi; xem lỗi từng mục.");
                ShowDetails(result.OmittedSourcePaths,result.OmittedPathsKnown,result.Warnings.Concat(result.Error is null ? [] : new[]{result.Error})
                    .Concat(pendingStaging.Select(file=>"Staging dở được giữ lại (chỉ dọn khi chọn rõ): "+file.Path)));
            });
        };
        cleanupButton.Click+=async(_,_)=>
        {
            using var dialog=new Form{Text="Chọn staging dở cần xóa",Size=new(850,370),StartPosition=FormStartPosition.CenterParent};
            var choices=new CheckedListBox{Dock=DockStyle.Fill,CheckOnClick=true,HorizontalScrollbar=true};
            foreach(var file in pendingStaging) choices.Items.Add(file.Path,false);
            var accept=new Button{Text="Xóa các staging đã đánh dấu",Dock=DockStyle.Bottom,Height=42,DialogResult=DialogResult.OK};
            var label=new Label{Text="Chỉ staging do phiên này tạo. File phục hồi đã commit, nguồn và kho được giữ nguyên.",Dock=DockStyle.Top,Height=40};
            dialog.Controls.Add(choices);dialog.Controls.Add(accept);dialog.Controls.Add(label);
            if(dialog.ShowDialog(this)!=DialogResult.OK) return;
            var selected=choices.CheckedIndices.Cast<int>().Select(index=>pendingStaging[index]).ToArray();
            if(selected.Length==0) return;
            await RunAsync(async ct=>
            {
                var results=await service.CleanupStagingAsync(selected,ct);
                foreach(var result in results.Where(item=>item.Deleted)) pendingStaging.RemoveAll(file=>file.Path==result.Path);
                details.Text=string.Join(Environment.NewLine,results.Select(item=>item.Path+": "+(item.Deleted ? "Đã dọn staging" : "Giữ nguyên: "+item.Error)));
                status.Text=$"Đã dọn {results.Count(item=>item.Deleted)}/{results.Length} staging được chọn; còn {pendingStaging.Count} staging.";
            });
        };
        cancelButton.Click+=(_,_)=>cancellation?.Cancel();
        FormClosing+=(_,e)=>{if(cancellation is not null) {e.Cancel=true;closePending=true;cancellation.Cancel();}};
        status.Text="Chọn manifest và thư mục trống riêng; xem trước chỉ đọc. Kho sao lưu được giữ nguyên.";
    }

    private RestoreRequest Request()=>new(manifest.Text,root.Text,string.IsNullOrWhiteSpace(filter.Text) ? null : filter.Text);
    private void ShowPreviewRows(RestorePreview value)
    {
        grid.RowCount=0;
        cellValue=(row,column)=>
        {
            if((uint)row>=(uint)value.Files.Length) return null;
            var file=value.Files[row];
            return column switch
            {
                0=>file.SourceRelativePath,
                1=>file.Length,
                2=>file.TargetExists ? "Xung đột tên — giữ file đang có" : file.ContentAvailable ? "Bản đích đúng hash; sẽ tạo file riêng" : "Thiếu/khác nội dung: "+file.Error,
                _=>null
            };
        };
        grid.RowCount=value.Files.Length;
        grid.Invalidate();
    }
    private void ShowResultRows(RestoreResult value)
    {
        grid.RowCount=0;
        cellValue=(row,column)=>
        {
            if((uint)row>=(uint)value.Files.Length) return null;
            var file=value.Files[row];
            return column switch
            {
                0=>file.SourceRelativePath,
                1=>"—",
                2=>file.State==RestoreFileState.Restored ? "Đã khôi phục, xác minh đạt" : file.State==RestoreFileState.Cancelled ? "Đã hủy: "+file.Error : "Thất bại: "+file.Error,
                _=>null
            };
        };
        grid.RowCount=value.Files.Length;
        grid.Invalidate();
    }
    private void InvalidatePreview() {preview=null;restoreButton.Enabled=false;}
    private void ShowDetails(IEnumerable<string> omitted,bool known,IEnumerable<string> messages)
    {
        details.Text=string.Join(Environment.NewLine,messages)+Environment.NewLine+
            (known ? "Đường dẫn nguồn không có trong manifest:" : "Không xác định đầy đủ danh sách đường nguồn thiếu:")+Environment.NewLine+
            string.Join(Environment.NewLine,omitted);
    }
    private async Task RunAsync(Func<CancellationToken,Task> operation)
    {
        if(cancellation is not null) return;
        operationGeneration++;
        using var cts=new CancellationTokenSource(); cancellation=cts;
        foreach(var input in inputs) input.Enabled=false;
        previewButton.Enabled=restoreButton.Enabled=cleanupButton.Enabled=false;cancelButton.Enabled=true;
        try {await operation(cts.Token);}
        catch(OperationCanceledException) {preview=null;status.Text="Đã hủy khôi phục; giữ nguyên kho và các file phục hồi dở.";}
        catch(Exception ex) {preview=null;status.Text="Khôi phục thất bại: "+ex.Message;}
        finally
        {
            operationGeneration++;
            cancellation=null;foreach(var input in inputs) input.Enabled=true;
            previewButton.Enabled=true;restoreButton.Enabled=preview?.CanRestore==true;cancelButton.Enabled=false;
            cleanupButton.Enabled=pendingStaging.Count>0;
            if(closePending) {closePending=false;Close();}
        }
    }
}
