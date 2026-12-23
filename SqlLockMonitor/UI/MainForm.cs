using System.Reflection;
using SqlLockMonitor.Models;
using SqlLockMonitor.Services;

namespace SqlLockMonitor.UI;

public sealed class MainForm : Form
{
    private readonly SqlLockService _sqlLockService = new();
    private readonly AppConfig _config;
    private readonly string _configPath;
    private readonly string? _configWarning;
    private CancellationTokenSource? _activeOperationCts;

    private List<LockRecord> _allRecords = [];
    private List<LockRecord> _displayedRecords = [];
    private HashSet<int> _blockerSessionIds = [];
    private int? _lastQuerySpid;
    private DateTime? _lastUpdatedAt;
    private bool _isBusy;

    // Connection panel controls
    private TextBox txt_ip = null!;
    private TextBox txt_username = null!;
    private TextBox txt_password = null!;
    private Button btn_query = null!;
    private Button btn_kill_selected = null!;

    // Filter panel controls
    private CheckBox chk_only_blocking = null!;
    private TextBox txt_filter_db = null!;
    private Label lbl_filter_summary = null!;

    // Result grid
    private DataGridView result_grid = null!;

    // Status bar controls
    private ToolStripStatusLabel lbl_connection_status = null!;
    private ToolStripStatusLabel lbl_record_count_and_time = null!;

    public MainForm(ConfigLoadResult? configLoadResult = null)
    {
        var loaded = configLoadResult ?? ConfigService.LoadOrCreate();
        _config = loaded.Config;
        _configPath = loaded.ConfigPath;
        _configWarning = loaded.WarningMessage;

        InitializeComponent();
        UpdateKillButtonState();

        if (!string.IsNullOrWhiteSpace(_configWarning))
        {
            SetConnectionStatus("設定檔載入異常（已改用預設值）", Color.FromArgb(180, 90, 0));
            Shown += (_, _) => MessageBox.Show(
                this,
                _configWarning,
                "設定檔警告",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
        }
    }

    private void InitializeComponent()
    {
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = "SQL Server Table Lock 監控與解除工具";
        Icon = AppIconProvider.Load() ?? Icon;
        Size = new Size(1024, 640);
        MinimumSize = new Size(880, 520);
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.Sizable;
        Font = new Font("Microsoft JhengHei UI", 9.5f);
        BackColor = Color.FromArgb(245, 247, 250);

        var rootLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(12, 10, 12, 6),
            ColumnCount = 1,
            RowCount = 3
        };
        rootLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        rootLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        rootLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        rootLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        rootLayout.Controls.Add(BuildConnectionPanel(), 0, 0);
        rootLayout.Controls.Add(BuildFilterPanel(), 0, 1);
        rootLayout.Controls.Add(BuildResultGridPanel(), 0, 2);

        Controls.Add(rootLayout);
        Controls.Add(BuildStatusBar());
    }

    private GroupBox BuildConnectionPanel()
    {
        var group = new GroupBox
        {
            Name = "connection_panel",
            Text = "連線設定",
            Dock = DockStyle.Fill,
            AutoSize = true,
            Padding = new Padding(10, 8, 10, 10),
            Margin = new Padding(0, 0, 0, 8),
            BackColor = Color.White
        };

        var outer = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            ColumnCount = 1,
            RowCount = 2
        };
        outer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        outer.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        outer.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        // Row 0: Input fields (IP, Username, Password)
        var fieldsRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            ColumnCount = 6,
            RowCount = 1,
            Margin = new Padding(0, 0, 0, 6)
        };
        fieldsRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        fieldsRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38f));
        fieldsRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        fieldsRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 30f));
        fieldsRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        fieldsRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 32f));

        var lblIp = CreateFieldLabel("伺服器 IP / Instance");
        txt_ip = new TextBox
        {
            Name = "txt_ip",
            Text = _config.ServerIp,
            Dock = DockStyle.Fill,
            Margin = new Padding(4, 4, 14, 4)
        };
        txt_ip.KeyDown += OnConnectionFieldKeyDown;

        var lblUser = CreateFieldLabel("帳號");
        txt_username = new TextBox
        {
            Name = "txt_username",
            Text = _config.Username,
            Dock = DockStyle.Fill,
            Margin = new Padding(4, 4, 14, 4)
        };
        txt_username.KeyDown += OnConnectionFieldKeyDown;

        var lblPass = CreateFieldLabel("密碼");
        txt_password = new TextBox
        {
            Name = "txt_password",
            Text = _config.Password,
            PasswordChar = '*',
            Dock = DockStyle.Fill,
            Margin = new Padding(4, 4, 2, 4)
        };
        txt_password.KeyDown += OnConnectionFieldKeyDown;

        fieldsRow.Controls.Add(lblIp, 0, 0);
        fieldsRow.Controls.Add(txt_ip, 1, 0);
        fieldsRow.Controls.Add(lblUser, 2, 0);
        fieldsRow.Controls.Add(txt_username, 3, 0);
        fieldsRow.Controls.Add(lblPass, 4, 0);
        fieldsRow.Controls.Add(txt_password, 5, 0);

        // Row 1: Action buttons + config/permission hint
        var actionsRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            ColumnCount = 3,
            RowCount = 1,
            Margin = new Padding(0)
        };
        actionsRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        actionsRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        actionsRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));

        btn_query = new Button
        {
            Name = "btn_query",
            Text = "查詢 Table Lock",
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(136, 32),
            Padding = new Padding(10, 2, 10, 2),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(0, 103, 192),
            ForeColor = Color.White,
            Font = new Font("Microsoft JhengHei UI", 9.5f, FontStyle.Bold),
            Cursor = Cursors.Hand,
            Margin = new Padding(2, 2, 10, 2)
        };
        btn_query.FlatAppearance.BorderSize = 0;
        btn_query.Click += async (_, _) => await QueryLocksAsync();

        btn_kill_selected = new Button
        {
            Name = "btn_kill_selected",
            Text = "刪除選取的 Lock (KILL)",
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(176, 32),
            Padding = new Padding(10, 2, 10, 2),
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Microsoft JhengHei UI", 9.5f, FontStyle.Bold),
            Cursor = Cursors.Hand,
            Enabled = false,
            Margin = new Padding(0, 2, 14, 2)
        };
        btn_kill_selected.FlatAppearance.BorderSize = 0;
        btn_kill_selected.EnabledChanged += (_, _) => ApplyKillButtonStyle();
        ApplyKillButtonStyle();
        btn_kill_selected.Click += async (_, _) => await KillSelectedLockAsync();

        var configFileName = Path.GetFileName(_configPath);
        var lblSecurityNote = new Label
        {
            Text = $"設定檔：{configFileName}（DB: {_config.Database} / Port: {_config.Port}）｜權限：VIEW SERVER STATE / sysadmin",
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            ForeColor = Color.FromArgb(100, 110, 125),
            Font = new Font("Microsoft JhengHei UI", 8.5f),
            Margin = new Padding(2, 8, 0, 4)
        };

        actionsRow.Controls.Add(btn_query, 0, 0);
        actionsRow.Controls.Add(btn_kill_selected, 1, 0);
        actionsRow.Controls.Add(lblSecurityNote, 2, 0);

        outer.Controls.Add(fieldsRow, 0, 0);
        outer.Controls.Add(actionsRow, 0, 1);

        group.Controls.Add(outer);
        return group;
    }

    private GroupBox BuildFilterPanel()
    {
        var group = new GroupBox
        {
            Name = "filter_panel",
            Text = "篩選條件 (前端過濾)",
            Dock = DockStyle.Fill,
            AutoSize = true,
            Padding = new Padding(10, 6, 10, 8),
            Margin = new Padding(0, 0, 0, 8),
            BackColor = Color.White
        };

        var panel = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            ColumnCount = 4,
            RowCount = 1
        };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 210f));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));

        chk_only_blocking = new CheckBox
        {
            Name = "chk_only_blocking",
            Text = "只顯示阻塞中 (WAIT / Blocker)",
            AutoSize = true,
            Checked = _config.OnlyBlocking,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(2, 5, 20, 5)
        };
        chk_only_blocking.CheckedChanged += (_, _) => ApplyFiltersAndBind();

        var lblDb = CreateFieldLabel("資料庫名稱篩選");
        txt_filter_db = new TextBox
        {
            Name = "txt_filter_db",
            Text = _config.FilterDb,
            Dock = DockStyle.Fill,
            PlaceholderText = "輸入資料庫名稱關鍵字...",
            Margin = new Padding(4, 3, 12, 3)
        };
        txt_filter_db.TextChanged += (_, _) => ApplyFiltersAndBind();

        lbl_filter_summary = new Label
        {
            Text = "粉紅=WAIT　淺橘=Blocker（雙擊列檢視完整 SQL）",
            AutoSize = true,
            Anchor = AnchorStyles.Right,
            ForeColor = Color.FromArgb(100, 110, 125),
            Font = new Font("Microsoft JhengHei UI", 8.5f),
            Margin = new Padding(8, 6, 2, 4)
        };

        panel.Controls.Add(chk_only_blocking, 0, 0);
        panel.Controls.Add(lblDb, 1, 0);
        panel.Controls.Add(txt_filter_db, 2, 0);
        panel.Controls.Add(lbl_filter_summary, 3, 0);

        group.Controls.Add(panel);
        return group;
    }

    private GroupBox BuildResultGridPanel()
    {
        var group = new GroupBox
        {
            Text = "鎖定清單",
            Dock = DockStyle.Fill,
            Padding = new Padding(10, 8, 10, 10),
            Margin = new Padding(0),
            BackColor = Color.White
        };

        result_grid = new DataGridView
        {
            Name = "result_grid",
            Dock = DockStyle.Fill,
            AutoGenerateColumns = false,
            ReadOnly = true,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            AllowUserToResizeRows = false,
            MultiSelect = false,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            RowHeadersVisible = false,
            BackgroundColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle,
            GridColor = Color.FromArgb(228, 232, 238),
            EnableHeadersVisualStyles = false,
            ColumnHeadersHeight = 32,
            ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing,
            RowTemplate = { Height = 28 }
        };

        typeof(DataGridView)
            .GetProperty("DoubleBuffered", BindingFlags.Instance | BindingFlags.NonPublic)
            ?.SetValue(result_grid, true);

        result_grid.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = Color.FromArgb(240, 243, 247),
            ForeColor = Color.FromArgb(30, 35, 45),
            Font = new Font("Microsoft JhengHei UI", 9.5f, FontStyle.Bold),
            Alignment = DataGridViewContentAlignment.MiddleLeft,
            Padding = new Padding(4, 0, 4, 0)
        };

        result_grid.DefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = Color.White,
            ForeColor = Color.FromArgb(30, 30, 30),
            SelectionBackColor = Color.FromArgb(0, 103, 192),
            SelectionForeColor = Color.White,
            Padding = new Padding(4, 0, 4, 0)
        };

        result_grid.AlternatingRowsDefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = Color.FromArgb(250, 251, 253)
        };

        AddColumn("session_id", "SPID", nameof(LockRecord.SessionId), 70, DataGridViewContentAlignment.MiddleRight);
        AddColumn("blocking_session_id", "Blocker ID", nameof(LockRecord.BlockingSessionId), 90, DataGridViewContentAlignment.MiddleRight);
        AddColumn("database_name", "資料庫", nameof(LockRecord.DatabaseName), 140);
        AddColumn("object_name", "Table / Object ID", nameof(LockRecord.ObjectName), 180);
        AddColumn("resource_type", "資源類型", nameof(LockRecord.ResourceType), 90);
        AddColumn("lock_mode", "鎖定模式", nameof(LockRecord.LockMode), 90);
        AddColumn("lock_status", "狀態", nameof(LockRecord.LockStatus), 80);
        AddColumn("login_name", "連線帳號", nameof(LockRecord.LoginName), 120);
        AddColumn("host_name", "來源電腦", nameof(LockRecord.HostName), 120);
        AddColumn("sql_text", "執行中的 SQL", nameof(LockRecord.SqlTextSingleLine), 300);

        result_grid.SelectionChanged += (_, _) => UpdateKillButtonState();
        result_grid.DataBindingComplete += (_, _) =>
        {
            result_grid.ClearSelection();
            result_grid.CurrentCell = null;
            UpdateKillButtonState();
        };
        result_grid.RowPrePaint += OnGridRowPrePaint;
        result_grid.CellDoubleClick += OnGridCellDoubleClick;

        group.Controls.Add(result_grid);
        return group;
    }

    private StatusStrip BuildStatusBar()
    {
        var strip = new StatusStrip
        {
            Name = "status_bar",
            SizingGrip = true,
            BackColor = Color.FromArgb(240, 243, 247)
        };

        lbl_connection_status = new ToolStripStatusLabel
        {
            Text = "連線狀態：尚未連線",
            ForeColor = Color.FromArgb(80, 90, 105),
            Padding = new Padding(6, 0, 12, 0)
        };

        lbl_record_count_and_time = new ToolStripStatusLabel
        {
            Text = "目前筆數：0 筆 | 最後更新：-",
            Spring = true,
            TextAlign = ContentAlignment.MiddleRight,
            ForeColor = Color.FromArgb(60, 70, 85),
            Padding = new Padding(0, 0, 8, 0)
        };

        strip.Items.Add(lbl_connection_status);
        strip.Items.Add(lbl_record_count_and_time);
        return strip;
    }

    private void AddColumn(
        string name,
        string headerText,
        string dataPropertyName,
        int width,
        DataGridViewContentAlignment alignment = DataGridViewContentAlignment.MiddleLeft)
    {
        var col = new DataGridViewTextBoxColumn
        {
            Name = name,
            HeaderText = headerText,
            DataPropertyName = dataPropertyName,
            Width = width,
            MinimumWidth = Math.Min(width, 60),
            SortMode = DataGridViewColumnSortMode.NotSortable,
            DefaultCellStyle = new DataGridViewCellStyle { Alignment = alignment }
        };
        result_grid.Columns.Add(col);
    }

    private static Label CreateFieldLabel(string text) => new()
    {
        Text = text,
        AutoSize = true,
        Anchor = AnchorStyles.Left,
        ForeColor = Color.FromArgb(40, 45, 55),
        Margin = new Padding(2, 6, 2, 6)
    };

    private void OnConnectionFieldKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Enter && !_isBusy)
        {
            e.SuppressKeyPress = true;
            _ = QueryLocksAsync();
        }
    }

    private bool TryBuildConnectionSettings(out ConnectionSettings settings)
    {
        settings = new ConnectionSettings();

        var ip = txt_ip.Text.Trim();
        if (string.IsNullOrEmpty(ip))
        {
            MessageBox.Show(this, "請輸入伺服器 IP / Instance。", "欄位驗證", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            txt_ip.Focus();
            return false;
        }

        var username = txt_username.Text.Trim();
        if (string.IsNullOrEmpty(username))
        {
            MessageBox.Show(this, "請輸入登入帳號。", "欄位驗證", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            txt_username.Focus();
            return false;
        }

        if (string.IsNullOrEmpty(txt_password.Text))
        {
            MessageBox.Show(this, "請輸入登入密碼。", "欄位驗證", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            txt_password.Focus();
            return false;
        }

        settings = new ConnectionSettings
        {
            ServerIp = ip,
            Port = _config.Port,
            Username = username,
            Password = txt_password.Text,
            Database = _config.Database,
            TrustServerCertificate = _config.TrustServerCertificate,
            TimeoutSeconds = _config.TimeoutSeconds
        };
        return true;
    }

    private async Task QueryLocksAsync()
    {
        if (_isBusy)
        {
            return;
        }

        if (!TryBuildConnectionSettings(out var settings))
        {
            return;
        }

        SetBusyState(true, "連線狀態：查詢中...", Color.FromArgb(0, 103, 192));
        _activeOperationCts?.Cancel();
        _activeOperationCts?.Dispose();
        _activeOperationCts = new CancellationTokenSource();

        try
        {
            var result = await _sqlLockService.QueryLocksAsync(settings, _activeOperationCts.Token);

            _allRecords = result.Records;
            _blockerSessionIds = LockFilter.GetBlockerSessionIds(_allRecords);
            _lastQuerySpid = result.CurrentSpid;
            _lastUpdatedAt = result.QueriedAt;

            ApplyFiltersAndBind();
            SetConnectionStatus($"連線狀態：成功（目前連線 SPID: {result.CurrentSpid}）", Color.FromArgb(16, 124, 16));
        }
        catch (OperationCanceledException)
        {
            SetConnectionStatus("連線狀態：已取消", Color.FromArgb(120, 120, 120));
        }
        catch (Exception ex)
        {
            var error = SqlErrorClassifier.Classify(ex);
            SetConnectionStatus($"連線狀態：失敗（{error.Title}）", Color.FromArgb(196, 43, 28));
            ShowErrorDialog(error);
        }
        finally
        {
            SetBusyState(false);
        }
    }

    private async Task KillSelectedLockAsync()
    {
        if (_isBusy)
        {
            return;
        }

        var selected = GetSelectedRecord();
        if (selected is null)
        {
            return;
        }

        var validation = KillValidator.ValidateKillTarget(selected.SessionId, _lastQuerySpid);
        if (!validation.IsValid)
        {
            MessageBox.Show(
                this,
                validation.ErrorMessage,
                "無法執行 KILL",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
            return;
        }

        if (!TryBuildConnectionSettings(out var settings))
        {
            return;
        }

        var dbDisplay = string.IsNullOrWhiteSpace(selected.DatabaseName) ? "(未指定)" : selected.DatabaseName;
        var hostDisplay = string.IsNullOrWhiteSpace(selected.HostName) ? "(未指定)" : selected.HostName;
        var confirmMessage =
            "確定要強制終止以下連線並釋放鎖定嗎？\n\n" +
            $"• SPID：{selected.SessionId}\n" +
            $"• 來源電腦：{hostDisplay}\n" +
            $"• 資料庫名稱：{dbDisplay}\n" +
            $"• 連線帳號：{(string.IsNullOrWhiteSpace(selected.LoginName) ? "(未指定)" : selected.LoginName)}\n" +
            $"• 鎖定模式 / 狀態：{selected.LockMode} / {selected.LockStatus}\n\n" +
            "此操作會立即中斷該 Session 並回滾其未提交交易。";

        var confirmResult = MessageBox.Show(
            this,
            confirmMessage,
            "確認刪除 Lock (KILL)",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning,
            MessageBoxDefaultButton.Button2);

        if (confirmResult != DialogResult.Yes)
        {
            return;
        }

        SetBusyState(true, $"連線狀態：正在執行 KILL {selected.SessionId}...", Color.FromArgb(196, 43, 28));
        _activeOperationCts?.Cancel();
        _activeOperationCts?.Dispose();
        _activeOperationCts = new CancellationTokenSource();

        var killSucceeded = false;
        try
        {
            await _sqlLockService.KillSessionAsync(
                settings,
                selected.SessionId,
                _lastQuerySpid,
                _activeOperationCts.Token);

            killSucceeded = true;
        }
        catch (InvalidOperationException invEx)
        {
            SetConnectionStatus("連線狀態：操作已拒絕", Color.FromArgb(196, 43, 28));
            MessageBox.Show(this, invEx.Message, "無法執行 KILL", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        catch (OperationCanceledException)
        {
            SetConnectionStatus("連線狀態：已取消", Color.FromArgb(120, 120, 120));
        }
        catch (Exception ex)
        {
            var error = SqlErrorClassifier.Classify(ex);
            SetConnectionStatus($"連線狀態：失敗（{error.Title}）", Color.FromArgb(196, 43, 28));
            ShowErrorDialog(error);
        }
        finally
        {
            SetBusyState(false);
        }

        if (killSucceeded)
        {
            await QueryLocksAsync();
        }
    }

    private void ApplyFiltersAndBind()
    {
        _displayedRecords = LockFilter.Apply(
            _allRecords,
            chk_only_blocking.Checked,
            txt_filter_db.Text);

        result_grid.DataSource = null;
        result_grid.DataSource = _displayedRecords;
        result_grid.ClearSelection();
        result_grid.CurrentCell = null;

        UpdateRecordCountAndTimestamp();
        UpdateKillButtonState();
    }

    private LockRecord? GetSelectedRecord()
    {
        if (result_grid.SelectedRows.Count == 0)
        {
            return null;
        }

        return result_grid.SelectedRows[0].DataBoundItem as LockRecord;
    }

    private void UpdateKillButtonState()
    {
        btn_kill_selected.Enabled = !_isBusy && result_grid.SelectedRows.Count > 0;
        ApplyKillButtonStyle();
    }

    private void ApplyKillButtonStyle()
    {
        btn_kill_selected.BackColor = btn_kill_selected.Enabled
            ? Color.FromArgb(196, 43, 28)
            : Color.FromArgb(208, 208, 208);
        btn_kill_selected.ForeColor = btn_kill_selected.Enabled
            ? Color.White
            : Color.FromArgb(120, 120, 120);
    }

    private void SetBusyState(bool busy, string? statusText = null, Color? statusColor = null)
    {
        _isBusy = busy;
        UseWaitCursor = busy;
        btn_query.Enabled = !busy;
        txt_ip.Enabled = !busy;
        txt_username.Enabled = !busy;
        txt_password.Enabled = !busy;
        UpdateKillButtonState();

        if (statusText is not null)
        {
            SetConnectionStatus(statusText, statusColor ?? Color.FromArgb(60, 70, 85));
        }
    }

    private void SetConnectionStatus(string text, Color color)
    {
        lbl_connection_status.Text = text;
        lbl_connection_status.ForeColor = color;
    }

    private void UpdateRecordCountAndTimestamp()
    {
        var timeText = _lastUpdatedAt.HasValue
            ? _lastUpdatedAt.Value.ToString("yyyy-MM-dd HH:mm:ss")
            : "-";

        var isFiltered = chk_only_blocking.Checked || !string.IsNullOrWhiteSpace(txt_filter_db.Text);
        var countText = isFiltered
            ? $"顯示 {_displayedRecords.Count} 筆 / 共 {_allRecords.Count} 筆"
            : $"目前筆數：{_allRecords.Count} 筆";

        lbl_record_count_and_time.Text = $"{countText} | 最後更新：{timeText}";
    }

    private void OnGridRowPrePaint(object? sender, DataGridViewRowPrePaintEventArgs e)
    {
        if (e.RowIndex < 0 || e.RowIndex >= _displayedRecords.Count)
        {
            return;
        }

        var record = _displayedRecords[e.RowIndex];
        var row = result_grid.Rows[e.RowIndex];

        if (record.IsWaiting)
        {
            row.DefaultCellStyle.BackColor = Color.FromArgb(253, 231, 233);
            row.DefaultCellStyle.ForeColor = Color.FromArgb(140, 20, 20);
        }
        else if (_blockerSessionIds.Contains(record.SessionId))
        {
            row.DefaultCellStyle.BackColor = Color.FromArgb(255, 244, 206);
            row.DefaultCellStyle.ForeColor = Color.FromArgb(130, 70, 0);
        }
        else
        {
            row.DefaultCellStyle.BackColor = e.RowIndex % 2 == 0
                ? Color.White
                : Color.FromArgb(250, 251, 253);
            row.DefaultCellStyle.ForeColor = Color.FromArgb(30, 30, 30);
        }
    }

    private void OnGridCellDoubleClick(object? sender, DataGridViewCellEventArgs e)
    {
        if (e.RowIndex < 0 || e.RowIndex >= _displayedRecords.Count)
        {
            return;
        }

        var record = _displayedRecords[e.RowIndex];
        var isBlocker = _blockerSessionIds.Contains(record.SessionId);
        using var dialog = new LockDetailDialog(record, isBlocker);
        dialog.ShowDialog(this);
    }

    private void ShowErrorDialog(SqlErrorInfo error)
    {
        var message = $"{error.UserMessage}\n\n詳細資訊：\n{error.TechnicalDetail}";
        MessageBox.Show(this, message, error.Title, MessageBoxButtons.OK, MessageBoxIcon.Error);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        _activeOperationCts?.Cancel();
        _activeOperationCts?.Dispose();
        base.OnFormClosing(e);
    }
}
