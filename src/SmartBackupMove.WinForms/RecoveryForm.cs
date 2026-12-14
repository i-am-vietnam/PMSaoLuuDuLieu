using SmartBackupMove.Core.Models;
using SmartBackupMove.Infrastructure.Recovery;

namespace SmartBackupMove.WinForms;

internal sealed class RecoveryForm : Form
{
    private readonly RecoveryService service;
    private readonly DataGridView grid=new(){Dock=DockStyle.Fill,ReadOnly=true,AllowUserToAddRows=false,AllowUserToDeleteRows=false,RowHeadersVisible=false,MultiSelect=false,SelectionMode=DataGridViewSelectionMode.FullRowSelect,AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill};
    private readonly ComboBox actions=new(){DropDownStyle=ComboBoxStyle.DropDownList,Width=330};
    private readonly TextBox alternative=new(){Width=280,PlaceholderText="Đường dẫn nguồn tương đối khác (hoàn tác)"};
    private readonly Label status=new(){Dock=DockStyle.Fill,AutoSize=false};
    private readonly Button inspect=new(){Text="Chỉ kiểm tra",AutoSize=true};
    private readonly Button reconcile=new(){Text="Đối soát kho / checkpoint WAL",AutoSize=true};
    private readonly Button execute=new(){Text="Thực hiện lựa chọn",AutoSize=true};
    private readonly Button cancel=new(){Text="Hủy",AutoSize=true,Enabled=false};
    private CancellationTokenSource? cancellation;
    private bool closePending;

    internal RecoveryForm(string destination,RecoveryReport initial)
    {
        service=new(destination); Text="Công việc chưa hoàn tất"; StartPosition=FormStartPosition.CenterParent; Size=new(1120,600);
        var layout=new TableLayoutPanel{Dock=DockStyle.Fill,RowCount=3,ColumnCount=1,Padding=new(10)};
        layout.RowStyles.Add(new(SizeType.Absolute,75)); layout.RowStyles.Add(new(SizeType.Percent,100)); layout.RowStyles.Add(new(SizeType.Absolute,85));
        layout.Controls.Add(status,0,0); layout.Controls.Add(grid,0,1);
        foreach(var title in new[]{"Job / Operation","Trạng thái","Hiện trạng / đề xuất"}) grid.Columns.Add(title,title);
        grid.Columns[2].FillWeight=300;
        var buttons=new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=true};
        buttons.Controls.AddRange([inspect,reconcile,actions,alternative,execute,cancel]); layout.Controls.Add(buttons,0,2); Controls.Add(layout);
        inspect.Click+=async(_,_)=>await RunAsync(async ct=>Render(await service.InspectAsync(ct)));
        reconcile.Click+=async(_,_)=>
        {
            if(MessageBox.Show(this,"Mở kho bằng writer lock và để SQLite đối soát/checkpoint WAL hợp lệ? Không tự nhận file, xóa WAL/SHM hay tiếp tục dọn nguồn.","Xác nhận đối soát kho",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes) return;
            await RunAsync(async ct=>Render(await service.ReconcileStoreAsync(ct)));
        };
        execute.Click+=async(_,_)=>
        {
            if(grid.CurrentRow?.Tag is not RecoveryItem item || actions.SelectedItem is not Choice choice) return;
            var undo=choice.Action is RecoveryAction.UndoQuarantine or RecoveryAction.UndoQuarantineToAlternative or RecoveryAction.AcknowledgeUndo or RecoveryAction.AcknowledgeSourceKept;
            var detail=undo ? $"Đổi tên ngược file đã xác minh, không ghi đè. Đích khác: {alternative.Text}\r\nDung lượng ổ nguồn CHƯA được giải phóng." : "Nguồn được giữ nguyên. Manifest phần vẫn ghi rõ job chưa đầy đủ.";
            if(MessageBox.Show(this,$"{choice.Label}\r\n{item.Description}\r\n{detail}","Xác nhận hành động phục hồi",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes) return;
            var chosenAlternative=alternative.Text;
            await RunAsync(async ct=>
            {
                var result=await service.ExecuteAsync(choice.Action,item.JobId,item.OperationId,item.LocationId,ct,chosenAlternative);
                Render(await service.InspectAsync(ct));
                if(!result.Succeeded) status.Text="Chưa hoàn tất: "+result.Error;
                else status.Text="Đã thực hiện lựa chọn. "+result.ManifestPath+"\r\n"+status.Text;
            });
        };
        cancel.Click+=(_,_)=>cancellation?.Cancel();
        grid.SelectionChanged+=(_,_)=>RefreshActions();
        FormClosing+=(_,e)=>{if(cancellation is not null) {e.Cancel=true; closePending=true; cancellation.Cancel();}};
        Render(initial);
    }
    private async Task RunAsync(Func<CancellationToken,Task> operation)
    {
        if(cancellation is not null) return;
        using var cts=new CancellationTokenSource(); cancellation=cts;
        inspect.Enabled=reconcile.Enabled=execute.Enabled=actions.Enabled=alternative.Enabled=false; cancel.Enabled=true;
        status.Text="Đang kiểm tra/xác minh. Hủy sẽ dừng ở điểm an toàn…";
        try {await operation(cts.Token);}
        catch(OperationCanceledException) {status.Text="Đã hủy; dữ liệu/journal được giữ để kiểm tra lại.";}
        catch(Exception ex) {status.Text="Lỗi phục hồi: "+ex.Message;}
        finally
        {
            cancellation=null; inspect.Enabled=reconcile.Enabled=actions.Enabled=alternative.Enabled=true; cancel.Enabled=false; RefreshActions();
            if(closePending) {closePending=false; Close();}
        }
    }
    private void Render(RecoveryReport report)
    {
        grid.Rows.Clear();
        foreach(var item in report.Items)
        {
            var index=grid.Rows.Add(item.OperationId?.ToString()??item.JobId.ToString(),item.State.ToString(),item.Description);
            grid.Rows[index].Tag=item;
        }
        status.Text=report.Error ?? (report.BlocksBackup ? "Kho còn mục chưa đối soát; Sao lưu mới bị khóa." : "Không còn mục recovery đang chờ. Đóng cửa sổ và quét lại trước Sao lưu.");
        if(report.RequiresReconciliation) status.Text+="\r\nWAL/công việc cần đối soát. Bấm Đối soát kho nếu muốn mở ghi và checkpoint SQLite.";
        RefreshActions();
    }
    private void RefreshActions()
    {
        actions.Items.Clear();
        if(grid.CurrentRow?.Tag is RecoveryItem item)
            foreach(var action in item.Actions) actions.Items.Add(new Choice(action,Label(action)));
        if(actions.Items.Count>0) actions.SelectedIndex=0;
        execute.Enabled=cancellation is null && actions.Items.Count>0;
    }
    private static string Label(RecoveryAction action)=>action switch
    {
        RecoveryAction.AdoptFinal=>"Nhận lại file cuối",
        RecoveryAction.ResumeStaging=>"Xác minh lại staging rồi tiếp tục",
        RecoveryAction.DiscardStaging=>"Bỏ staging của operation này",
        RecoveryAction.MarkOrphaned=>"Đánh dấu mồ côi (giữ file)",
        RecoveryAction.FinalizePartialManifest=>"Hoàn tất manifest cho phần đã commit",
        RecoveryAction.InvalidateLocation=>"Vô hiệu location / xác nhận thiếu bản sao",
        RecoveryAction.AcknowledgeJob=>"Xác nhận đã đối soát job không có mapping",
        RecoveryAction.UndoQuarantine=>"Hoàn tác về vị trí nguồn ban đầu",
        RecoveryAction.UndoQuarantineToAlternative=>"Hoàn tác đến đường dẫn nguồn khác",
        RecoveryAction.AcknowledgeUndo=>"Xác minh và ghi nhận hoàn tác đã đổi tên",
        RecoveryAction.AcknowledgeSourceKept=>"Xác minh và ghi nhận nguồn chưa bị dọn",
        _=>throw new ArgumentOutOfRangeException(nameof(action))
    };
    private sealed record Choice(RecoveryAction Action,string Label) {public override string ToString()=>Label;}
}
