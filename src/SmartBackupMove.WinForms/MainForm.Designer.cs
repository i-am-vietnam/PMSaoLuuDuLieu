#nullable enable

namespace SmartBackupMove.WinForms;

partial class MainForm
{
    private System.ComponentModel.IContainer? components;
    private TextBox sourceTextBox = null!;
    private TextBox destinationTextBox = null!;
    private DataGridView planGrid = null!;
    private ToolStripStatusLabel statusLabel = null!;
    private Button scanButton = null!;
    private Button cancelButton = null!;
    private Button exportButton = null!;
    private Button backupButton = null!;
    private Button recoveryButton = null!;
    private Button restoreButton = null!;
    private TextBox includeTextBox = null!;
    private RadioButton backupRadio = null!;
    private RadioButton moveRadio = null!;
    private Button cleanupButton = null!;
    private ComboBox actionFilter = null!;
    private Label noticeLabel = null!;
    private readonly List<Button> chooseButtons = [];
    private Label progressLabel = null!;

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            components?.Dispose();
        base.Dispose(disposing);
    }

    private void InitializeComponent()
    {
        components = new System.ComponentModel.Container();
        var toolTip = new ToolTip(components) { ShowAlways = true };
        SuspendLayout();
        Text = "Smart Backup & Move";
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(1240, 680);
        MinimumSize = new Size(900, 520);
        AutoScaleMode = AutoScaleMode.Font;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6, Padding = new Padding(12)
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 82));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 116));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 80));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));

        noticeLabel = new Label
        {
            Dock = DockStyle.Fill, AutoSize = false,
            Text = "Quét và xem trước chỉ đọc. Chỉ tạo kho và chép dữ liệu sau khi bấm Sao lưu rồi xác nhận.\r\nPlaceholder cloud chưa được sao lưu; kế hoạch thiếu bị khóa. Move cần Backup đầy đủ và xác nhận riêng.",
            BackColor = Color.FromArgb(235, 244, 255), Padding = new Padding(8)
        };
        layout.Controls.Add(noticeLabel, 0, 0);

        var roots = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 3 };
        roots.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 70));
        roots.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        roots.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 90));
        roots.RowStyles.Add(new RowStyle(SizeType.Percent, 33));
        roots.RowStyles.Add(new RowStyle(SizeType.Percent, 33));
        roots.RowStyles.Add(new RowStyle(SizeType.Percent, 34));
        sourceTextBox = new TextBox { Dock = DockStyle.Fill, ReadOnly = true, PlaceholderText = "Chọn thư mục nguồn" };
        destinationTextBox = new TextBox { Dock = DockStyle.Fill, ReadOnly = true, PlaceholderText = "Chọn thư mục đích" };
        roots.Controls.Add(new Label { Text = "Nguồn:", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0);
        roots.Controls.Add(new Label { Text = "Đích:", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 1);
        roots.Controls.Add(sourceTextBox, 1, 0);
        roots.Controls.Add(destinationTextBox, 1, 1);
        roots.Controls.Add(new Label { Text = "Bộ lọc:", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 2);
        includeTextBox = new TextBox { Dock = DockStyle.Fill, PlaceholderText = "Tất cả file; ví dụ **/*.pdf;*.txt" };
        toolTip.SetToolTip(includeTextBox, "Glob include, phân cách bằng ;. Đổi bộ lọc làm kế hoạch hết hiệu lực.");
        roots.Controls.Add(includeTextBox, 1, 2);
        for (var row = 0; row < 2; row++)
        {
            var choose = new Button { Text = "Chọn", Dock = DockStyle.Fill };
            var isSource = row == 0;
            choose.Click += (_, _) => ChooseRoot(isSource);
            chooseButtons.Add(choose);
            roots.Controls.Add(choose, 2, row);
        }
        layout.Controls.Add(roots, 0, 1);

        var modes = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
        modes.Controls.Add(new Label { Text = "Chế độ:", AutoSize = true, Margin = new Padding(3, 7, 12, 3) });
        backupRadio = new RadioButton { Text = "Sao lưu", Checked = true, AutoSize = true };
        modes.Controls.Add(backupRadio);
        moveRadio = new RadioButton { Text = "Move qua vùng cách ly", Enabled = SmartBackupMove.Core.Models.MoveFeatures.MoveFeatureVerified, AutoSize = true };
        toolTip.SetToolTip(moveRadio, "Sau Sao lưu hoàn tất, chọn Move và duyệt riêng từng file. Cần hai volume NTFS; nguồn vào quarantine, chưa giải phóng dung lượng.");
        modes.Controls.Add(moveRadio);
        sourceTextBox.TextChanged += RequestChanged;
        destinationTextBox.TextChanged += RequestChanged;
        includeTextBox.TextChanged += RequestChanged;
        backupRadio.CheckedChanged += RequestChanged;
        moveRadio.CheckedChanged += RequestChanged;
        modes.Controls.Add(new Label { Text = "Move: xác minh mới → quarantine cùng volume nguồn", AutoSize = true, Margin = new Padding(12, 7, 3, 3) });
        layout.Controls.Add(modes, 0, 2);

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = true };
        scanButton = new Button { Text = "Quét và xem trước", AutoSize = true, Padding = new Padding(6), Enabled = false };
        scanButton.Click += StartScan;
        buttons.Controls.Add(scanButton);
        exportButton = new Button { Text = "Lưu báo cáo", AutoSize = true, Padding = new Padding(6), Enabled = false };
        exportButton.Click += SaveReport;
        buttons.Controls.Add(exportButton);
        backupButton=new Button {Text="Sao lưu",Enabled=false,AutoSize=true,Padding=new Padding(6)};
        backupButton.Click+=StartBackup;
        buttons.Controls.Add(backupButton);
        recoveryButton=new Button{Text="Kiểm tra/đối soát kho",AutoSize=true,Padding=new Padding(6),Enabled=false};
        recoveryButton.Click+=StartRecovery; buttons.Controls.Add(recoveryButton);
        restoreButton=new Button{Text="Khôi phục",AutoSize=true,Padding=new Padding(6)};
        restoreButton.Click+=(_,_)=>{using var form=new RestoreForm();form.ShowDialog(this);};
        buttons.Controls.Add(restoreButton);
        cleanupButton=new Button {Text="Dọn nguồn đã xác minh",Enabled=false,AutoSize=true,Padding=new Padding(6)};
        cleanupButton.Click+=StartCleanup;buttons.Controls.Add(cleanupButton);
        cancelButton = new Button { Text = "Hủy", Enabled = false, AutoSize = true, Padding = new Padding(6) };
        cancelButton.Click += (_, _) => scanCancellation?.Cancel();
        buttons.Controls.Add(cancelButton);
        buttons.Controls.Add(new Label { Text = "Hiển thị:", AutoSize = true, Margin = new Padding(8, 10, 3, 3) });
        actionFilter = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 240 };
        actionFilter.Items.Add("Tất cả hành động");
        foreach (var kind in Enum.GetValues<SmartBackupMove.Core.Models.ActionKind>())
            actionFilter.Items.Add(SmartBackupMove.Core.Planning.PlanText.Action(kind));
        actionFilter.SelectedIndex = 0;
        actionFilter.SelectedIndexChanged += (_, _) => RenderPlan();
        buttons.Controls.Add(actionFilter);
        layout.Controls.Add(buttons, 0, 3);

        planGrid = new DataGridView
        {
            Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false,
            AllowUserToDeleteRows = false, RowHeadersVisible = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            BackgroundColor = SystemColors.Window, AutoGenerateColumns = false, VirtualMode = true
        };
        foreach (var title in new[] { "Nguồn", "Bản đích thực tế", "Hành động", "Lý do", "Xác minh", "Dọn nguồn" })
            planGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = title, Name = "Column" + planGrid.Columns.Count, MinimumWidth = 100 });
        planGrid.Columns[0].FillWeight = 150;
        planGrid.Columns[1].FillWeight = 150;
        planGrid.Columns[3].FillWeight = 180;
        planGrid.CellValueNeeded += (_, e) =>
        {
            if (e.RowIndex >= 0 && e.RowIndex < displayRows.Count)
                e.Value = displayRows[e.RowIndex][e.ColumnIndex];
        };
        layout.Controls.Add(planGrid, 0, 4);
        progressLabel = new Label
        {
            Text = "Tiến độ: chưa có tác vụ I/O | Byte đã đọc: 0 | Byte đã chép: 0",
            Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft
        };
        layout.Controls.Add(progressLabel, 0, 5);

        var status = new StatusStrip();
        statusLabel = new ToolStripStatusLabel("Chưa quét | File: 0 | Byte: 0 | Lỗi: 0 | Loại trừ: 0 | Cảnh báo: 0");
        status.Items.Add(statusLabel);
        Controls.Add(layout);
        Controls.Add(status);
        FormClosing += CloseDuringScan;
        ResumeLayout(true);
    }
}
