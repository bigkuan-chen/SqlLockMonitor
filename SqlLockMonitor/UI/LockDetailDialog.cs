using SqlLockMonitor.Models;

namespace SqlLockMonitor.UI;

public sealed class LockDetailDialog : Form
{
    public LockDetailDialog(LockRecord record, bool isBlocker)
    {
        Text = $"鎖定詳細資訊 - SPID {record.SessionId}";
        Icon = AppIconProvider.Load() ?? Icon;
        Size = new Size(680, 460);
        MinimumSize = new Size(520, 360);
        StartPosition = FormStartPosition.CenterParent;
        Font = new Font("Microsoft JhengHei UI", 9.5f);
        BackColor = Color.White;
        ShowInTaskbar = false;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(14),
            ColumnCount = 1,
            RowCount = 3
        };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var infoGrid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            ColumnCount = 4,
            Margin = new Padding(0, 0, 0, 10)
        };
        infoGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        infoGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        infoGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        infoGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));

        AddField(infoGrid, 0, 0, "SPID：", isBlocker ? $"{record.SessionId} (Blocker)" : record.SessionId.ToString());
        AddField(infoGrid, 0, 2, "Blocker ID：", record.BlockingSessionId.ToString());
        AddField(infoGrid, 1, 0, "資料庫：", record.DatabaseName);
        AddField(infoGrid, 1, 2, "Table / Object ID：", record.ObjectName);
        AddField(infoGrid, 2, 0, "資源類型：", record.ResourceType);
        AddField(infoGrid, 2, 2, "鎖定模式 / 狀態：", $"{record.LockMode} / {record.LockStatus}");
        AddField(infoGrid, 3, 0, "連線帳號：", record.LoginName);
        AddField(infoGrid, 3, 2, "來源電腦：", record.HostName);

        var sqlGroup = new GroupBox
        {
            Text = "執行中的 SQL (前 500 字元)",
            Dock = DockStyle.Fill,
            Padding = new Padding(8)
        };

        var txtSql = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Both,
            WordWrap = true,
            Font = new Font("Consolas", 10f),
            BackColor = Color.FromArgb(248, 249, 250),
            Text = string.IsNullOrWhiteSpace(record.SqlText) ? "(無正在執行的 SQL 文字)" : record.SqlText
        };
        sqlGroup.Controls.Add(txtSql);

        var buttonPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            Margin = new Padding(0, 10, 0, 0)
        };

        var btnClose = new Button
        {
            Text = "關閉",
            Width = 90,
            Height = 32,
            DialogResult = DialogResult.OK
        };

        var btnCopy = new Button
        {
            Text = "複製 SQL",
            Width = 100,
            Height = 32,
            Enabled = !string.IsNullOrWhiteSpace(record.SqlText)
        };
        btnCopy.Click += (_, _) =>
        {
            if (!string.IsNullOrWhiteSpace(record.SqlText))
            {
                Clipboard.SetText(record.SqlText);
                btnCopy.Text = "已複製";
            }
        };

        buttonPanel.Controls.Add(btnClose);
        buttonPanel.Controls.Add(btnCopy);

        layout.Controls.Add(infoGrid, 0, 0);
        layout.Controls.Add(sqlGroup, 0, 1);
        layout.Controls.Add(buttonPanel, 0, 2);

        Controls.Add(layout);
        AcceptButton = btnClose;
        CancelButton = btnClose;
    }

    private static void AddField(TableLayoutPanel table, int row, int col, string label, string value)
    {
        var lbl = new Label
        {
            Text = label,
            AutoSize = true,
            Font = new Font("Microsoft JhengHei UI", 9.5f, FontStyle.Bold),
            ForeColor = Color.FromArgb(60, 60, 60),
            Margin = new Padding(0, 3, 6, 3)
        };
        var val = new Label
        {
            Text = string.IsNullOrEmpty(value) ? "-" : value,
            AutoSize = true,
            ForeColor = Color.FromArgb(20, 20, 20),
            Margin = new Padding(0, 3, 12, 3)
        };
        table.Controls.Add(lbl, col, row);
        table.Controls.Add(val, col + 1, row);
    }
}
