using SmartBackupMove.Core.Models;
using SmartBackupMove.Infrastructure.Cleanup;
using SmartBackupMove.Infrastructure.Storage;

namespace SmartBackupMove.WinForms;

internal sealed class CleanupForm : Form
{
    private readonly CheckedListBox files=new(){Dock=DockStyle.Fill,CheckOnClick=true};
    private readonly TextBox quarantine=new(){Dock=DockStyle.Fill,PlaceholderText="Đường dẫn quarantine mới hoặc đã có marker; ngoài hai cây, cùng volume nguồn"};
    private readonly Button execute=new(){Text="Xác minh mới và chuyển vào quarantine",AutoSize=true,Enabled=false};
    private readonly Button cancel=new(){Text="Hủy",AutoSize=true,Enabled=false};
    private readonly Label status=new(){Dock=DockStyle.Fill,Text="Dung lượng ổ nguồn CHƯA được giải phóng."};
    private CancellationTokenSource? cancellation;
    private bool closePending;
    private BackupManifest? manifest;
    internal CleanupForm(string destination,Guid job,string digest)
    {
        Text="Dọn nguồn đã xác minh — xác nhận danh sách";Size=new(1000,620);StartPosition=FormStartPosition.CenterParent;
        var panel=new TableLayoutPanel {Dock=DockStyle.Fill,RowCount=4,ColumnCount=1,Padding=new(12)};
        panel.RowStyles.Add(new(SizeType.Absolute,85));panel.RowStyles.Add(new(SizeType.Percent,100));panel.RowStyles.Add(new(SizeType.Absolute,35));panel.RowStyles.Add(new(SizeType.Absolute,60));
        panel.Controls.Add(status,0,0);panel.Controls.Add(files,0,1);panel.Controls.Add(quarantine,0,2);
        var buttons=new FlowLayoutPanel {Dock=DockStyle.Fill};buttons.Controls.AddRange([execute,cancel]);panel.Controls.Add(buttons,0,3);Controls.Add(panel);
        Shown+=async(_,_)=>
        {
            if(!MoveFeatures.MoveFeatureVerified) {status.Text="Move đang khóa: chưa kiểm chứng native hai volume.";return;}
            try
            {
                manifest=await ManifestStore.ReadFileAsync(Path.Combine(destination,".smartbackup","manifests",job+".json"),CancellationToken.None);
                if(manifest.SchemaVersion!=1||manifest.IsPartial||!manifest.ScanComplete||!manifest.Errors.IsEmpty||manifest.PlanDigest!=digest) throw new IOException("Manifest chưa đủ điều kiện.");
                foreach(var mapping in manifest.Mappings) files.Items.Add(new Choice(mapping),false);
                status.Text=$"Nguồn: {manifest.SourceRoot.DisplayPath} (volume {manifest.SourceRoot.Identity.VolumeId})\r\nĐích: {destination} (volume {manifest.DestinationRoot.Identity.VolumeId})\r\nDung lượng ổ nguồn CHƯA được giải phóng.";
                execute.Enabled=true;
            }
            catch(Exception ex) {status.Text="Không mở bước Move: "+ex.Message;}
        };
        execute.Click+=async(_,_)=>
        {
            if(!MoveFeatures.MoveFeatureVerified||manifest is null||cancellation is not null) return;
            var selected=files.CheckedItems.Cast<Choice>().Select(c=>c.Mapping).ToArray();if(selected.Length==0) return;
            var q=quarantine.Text;var detail=$"Nguồn: {manifest.SourceRoot.DisplayPath} | volume {manifest.SourceRoot.Identity.VolumeId}\r\nĐích: {destination} | volume {manifest.DestinationRoot.Identity.VolumeId}\r\n{selected.Length:N0} file, {selected.Sum(m=>m.ContentKey.Length):N0} byte logic.\r\nQuarantine: {q}\r\nDung lượng ổ nguồn CHƯA được giải phóng.\r\nĐối chiếu lại bytes từng file; gặp lỗi sẽ dừng, không tự xóa.";
            if(MessageBox.Show(this,detail,"Xác nhận Move vào quarantine",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes) return;
            using var cts=new CancellationTokenSource();cancellation=cts;execute.Enabled=files.Enabled=quarantine.Enabled=false;cancel.Enabled=true;
            var confirmed=DateTimeOffset.UtcNow;var completed=0;
            try
            {
                var service=new SourceQuarantineService();
                foreach(var mapping in selected)
                {
                    cts.Token.ThrowIfCancellationRequested();
                    var request=new CleanupRequest(destination,job,mapping.MappingId,digest,q,BackupMode.Move,true,true,confirmed);
                    await using var session=await service.VerifyAsync(request,cts.Token);
                    var result=await service.MoveAsync(session,session.Token,cts.Token);
                    if(!result.Succeeded) throw new IOException(result.Error);
                    completed++;status.Text=$"Đã vào quarantine {completed}/{selected.Length}. Dung lượng ổ nguồn CHƯA được giải phóng.";
                }
            }
            catch(Exception ex) {status.Text=$"Đã vào quarantine {completed}/{selected.Length}; dừng: {ex.Message}. Dùng Kiểm tra/đối soát kho để hoàn tác. Dung lượng ổ nguồn CHƯA được giải phóng.";}
            finally {cancellation=null;cancel.Enabled=false;if(closePending) Close();}
        };
        cancel.Click+=(_,_)=>cancellation?.Cancel();
        FormClosing+=(_,e)=>{if(cancellation is not null) {e.Cancel=true;closePending=true;cancellation.Cancel();}};
    }
    private sealed record Choice(ManifestMapping Mapping)
    {public override string ToString()=>$"{Mapping.SourceRelativePath} → {Mapping.DestinationRelativePath} | {Mapping.ContentKey.Length:N0} byte";}
}
