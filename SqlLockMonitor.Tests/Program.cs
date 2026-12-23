using System.Net.Sockets;
using Microsoft.Data.SqlClient;
using SqlLockMonitor.Models;
using SqlLockMonitor.Services;
using SqlLockMonitor.UI;

namespace SqlLockMonitor.Tests;

internal static class Program
{
    private static int _passed;
    private static int _failed;

    [STAThread]
    private static int Main()
    {
        Run("ConnectionSettings: default DataSource appends port 1433", TestDefaultDataSource);
        Run("ConnectionSettings: preserves named instance and explicit ports", TestCustomDataSources);
        Run("ConnectionSettings: builds valid SqlConnectionString matching spec", TestConnectionString);
        Run("LockFilter: filters WAIT, blocked, and Blocker sessions accurately", TestLockFilterBlocking);
        Run("LockFilter: filters by database name case-insensitively", TestLockFilterDatabase);
        Run("KillValidator: blocks system SPID <= 50 and own @@SPID", TestKillValidator);
        Run("SqlErrorClassifier: classifies login, connection, permission, self-kill, inactive", TestErrorClassifier);
        Run("SqlLockService: query SQL template includes required columns and filters", TestQueryTemplate);
        Run("ObjectNameResolver: quotes identifiers, builds NOLOCK SQL, and applies resolved names", TestObjectNameResolver);
        Run("ConfigService: creates default config.json when missing and loads custom values", TestConfigServiceLoadAndCreate);
        Run("ConfigService: falls back safely with warning on malformed JSON", TestConfigServiceMalformedFallback);
        Run("MainForm: UI controls, defaults, columns, and selection state match spec", TestMainFormUi);
        Run("MainForm: populates fields from custom config.json", TestMainFormCustomConfig);

        Console.WriteLine();
        Console.WriteLine($"Test Summary: {_passed} passed, {_failed} failed.");
        return _failed == 0 ? 0 : 1;
    }

    private static void Run(string name, Action test)
    {
        try
        {
            test();
            _passed++;
            Console.WriteLine($"[PASS] {name}");
        }
        catch (Exception ex)
        {
            _failed++;
            Console.WriteLine($"[FAIL] {name}: {ex.Message}");
        }
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new Exception(message);
        }
    }

    private static void AssertEqual<T>(T expected, T actual, string label)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new Exception($"{label}: expected '{expected}', got '{actual}'");
        }
    }

    private static void TestDefaultDataSource()
    {
        var settings = new ConnectionSettings();
        AssertEqual("192.168.1.4,1433", settings.BuildDataSource(), "DataSource");
        AssertEqual("administrator", settings.Username, "Username");
        AssertEqual("", settings.Password, "Password");
        AssertEqual("master", settings.Database, "Database");
        AssertEqual(true, settings.TrustServerCertificate, "TrustServerCertificate");
        AssertEqual(10, settings.TimeoutSeconds, "TimeoutSeconds");
    }

    private static void TestCustomDataSources()
    {
        AssertEqual("192.168.1.4\\SQLEXPRESS", new ConnectionSettings { ServerIp = "192.168.1.4\\SQLEXPRESS" }.BuildDataSource(), "Named instance");
        AssertEqual("192.168.1.4,14330", new ConnectionSettings { ServerIp = "192.168.1.4,14330" }.BuildDataSource(), "Comma port");
        AssertEqual("192.168.1.4,14330", new ConnectionSettings { ServerIp = "192.168.1.4:14330" }.BuildDataSource(), "Colon port");
    }

    private static void TestConnectionString()
    {
        var settings = new ConnectionSettings
        {
            ServerIp = "192.168.1.4",
            Username = "administrator",
            Password = "secret"
        };

        var cs = settings.BuildConnectionString();
        var parsed = new SqlConnectionStringBuilder(cs);

        AssertEqual("192.168.1.4,1433", parsed.DataSource, "DataSource");
        AssertEqual("master", parsed.InitialCatalog, "InitialCatalog");
        AssertEqual("administrator", parsed.UserID, "UserID");
        AssertEqual("secret", parsed.Password, "Password");
        AssertEqual(false, parsed.IntegratedSecurity, "IntegratedSecurity");
        AssertEqual(true, parsed.TrustServerCertificate, "TrustServerCertificate");
        AssertEqual(10, parsed.ConnectTimeout, "ConnectTimeout");
    }

    private static void TestLockFilterBlocking()
    {
        var records = new List<LockRecord>
        {
            new() { SessionId = 52, BlockingSessionId = 0, DatabaseName = "ERP", LockStatus = "GRANT" },  // Blocker of 55
            new() { SessionId = 55, BlockingSessionId = 52, DatabaseName = "ERP", LockStatus = "WAIT" },  // Waiting on 52
            new() { SessionId = 60, BlockingSessionId = 0, DatabaseName = "ERP", LockStatus = "GRANT" },  // Unrelated normal lock
            new() { SessionId = 61, BlockingSessionId = 0, DatabaseName = "HR", LockStatus = "WAIT" }     // Waiting without blocker id
        };

        var filtered = LockFilter.Apply(records, onlyBlocking: true, databaseFilter: null);
        AssertEqual(3, filtered.Count, "Filtered count");
        Assert(filtered.Any(r => r.SessionId == 52), "Should include blocker session 52");
        Assert(filtered.Any(r => r.SessionId == 55), "Should include waiting session 55");
        Assert(filtered.Any(r => r.SessionId == 61), "Should include waiting session 61");
        Assert(!filtered.Any(r => r.SessionId == 60), "Should exclude non-blocking GRANT session 60");
    }

    private static void TestLockFilterDatabase()
    {
        var records = new List<LockRecord>
        {
            new() { SessionId = 52, BlockingSessionId = 0, DatabaseName = "OrderDB", LockStatus = "GRANT" },
            new() { SessionId = 55, BlockingSessionId = 52, DatabaseName = "OrderDB", LockStatus = "WAIT" },
            new() { SessionId = 60, BlockingSessionId = 0, DatabaseName = "InventoryDB", LockStatus = "GRANT" }
        };

        var dbOnly = LockFilter.Apply(records, onlyBlocking: false, databaseFilter: "order");
        AssertEqual(2, dbOnly.Count, "DB filter count");

        var combined = LockFilter.Apply(records, onlyBlocking: true, databaseFilter: "inventory");
        AssertEqual(0, combined.Count, "Combined filter count");
    }

    private static void TestKillValidator()
    {
        Assert(!KillValidator.ValidateKillTarget(0, 70).IsValid, "SPID 0 should fail");
        Assert(!KillValidator.ValidateKillTarget(1, 70).IsValid, "SPID 1 should fail");
        Assert(!KillValidator.ValidateKillTarget(50, 70).IsValid, "SPID 50 should fail");
        Assert(!KillValidator.ValidateKillTarget(70, 70).IsValid, "Own @@SPID should fail");
        Assert(KillValidator.ValidateKillTarget(51, 70).IsValid, "SPID 51 should pass");
        AssertEqual("KILL 51;", KillValidator.BuildKillSql(51), "BuildKillSql");
    }

    private static void TestErrorClassifier()
    {
        var login = SqlErrorClassifier.ClassifySqlError(18456, "Login failed");
        AssertEqual(SqlErrorCategory.LoginFailed, login.Category, "18456");
        Assert(login.UserMessage.Contains("帳號") && login.UserMessage.Contains("密碼"), "Login message");

        var conn = SqlErrorClassifier.ClassifySqlError(-2, "Timeout expired");
        AssertEqual(SqlErrorCategory.ConnectionFailed, conn.Category, "-2");
        Assert(conn.UserMessage.Contains("1433") && conn.UserMessage.Contains("防火牆"), "Conn message");

        var sock = SqlErrorClassifier.Classify(new SocketException());
        AssertEqual(SqlErrorCategory.ConnectionFailed, sock.Category, "SocketException");

        var perm1 = SqlErrorClassifier.ClassifySqlError(297, "VIEW SERVER STATE denied");
        AssertEqual(SqlErrorCategory.PermissionDenied, perm1.Category, "297");
        Assert(perm1.UserMessage.Contains("VIEW SERVER STATE"), "Permission message");

        var perm2 = SqlErrorClassifier.ClassifySqlError(6102, "KILL permission denied");
        AssertEqual(SqlErrorCategory.PermissionDenied, perm2.Category, "6102");
        Assert(perm2.UserMessage.Contains("ALTER ANY CONNECTION"), "KILL permission message");

        var selfKill = SqlErrorClassifier.ClassifySqlError(6104, "Cannot use KILL to kill your own process");
        AssertEqual(SqlErrorCategory.SelfKillNotAllowed, selfKill.Category, "6104");

        var inactive = SqlErrorClassifier.ClassifySqlError(6106, "Process ID is not active");
        AssertEqual(SqlErrorCategory.ProcessNotActive, inactive.Category, "6106");
    }

    private static void TestQueryTemplate()
    {
        var sql = SqlLockService.QueryLocksSql;
        Assert(sql.Contains("sys.dm_tran_locks"), "Uses sys.dm_tran_locks");
        Assert(sql.Contains("IN ('OBJECT', 'PAGE', 'KEY')"), "Filters OBJECT/PAGE/KEY");
        Assert(sql.Contains("SUBSTRING(st.text, 1, 500) AS sql_text"), "Extracts sql_text");
        Assert(sql.Contains("CASE WHEN tl.request_status = 'WAIT' THEN 0 ELSE 1 END"), "Orders WAIT first");
    }

    private static void TestObjectNameResolver()
    {
        AssertEqual("[ERP]", ObjectNameResolver.QuoteSqlIdentifier("ERP"), "Simple DB name");
        AssertEqual("[My DB ]]1]]]", ObjectNameResolver.QuoteSqlIdentifier("My DB ]1]"), "Escaped DB name");

        var sql = ObjectNameResolver.BuildBatchLookupSql("UOF", [1419152101, 1906105831], [72057594047037440L]);
        Assert(sql.Contains("SET LOCK_TIMEOUT 2000;"), "Sets lock timeout");
        Assert(sql.Contains("[UOF].sys.all_objects o WITH (NOLOCK)"), "Queries all_objects with NOLOCK");
        Assert(sql.Contains("[UOF].sys.partitions p WITH (NOLOCK)"), "Queries partitions with NOLOCK");
        Assert(sql.Contains("@o0, @o1"), "Parameterized object IDs");
        Assert(sql.Contains("@h0"), "Parameterized hobt IDs");
        Assert(sql.Contains("UNION"), "Combines OBJECT and HOBT queries");

        var records = new List<LockRecord>
        {
            new() { SessionId = 51, DatabaseName = "UOF", ResourceType = "OBJECT", ObjectName = "1419152101" },
            new() { SessionId = 52, DatabaseName = "UOF", ResourceType = "PAGE", ObjectName = "72057594047037440" },
            new() { SessionId = 53, DatabaseName = "UOF", ResourceType = "KEY", ObjectName = "72057594047037440" },
            new() { SessionId = 54, DatabaseName = "UOF", ResourceType = "OBJECT", ObjectName = "999999" }
        };

        var map = new Dictionary<ObjectNameResolver.LookupKey, string>
        {
            [new ObjectNameResolver.LookupKey("UOF", IsHobt: false, 1419152101)] = "dbo.TB_WKF_TASK",
            [new ObjectNameResolver.LookupKey("UOF", IsHobt: true, 72057594047037440L)] = "dbo.TB_WKF_TASK_NODE"
        };

        var resolved = ObjectNameResolver.ApplyResolvedNames(records, map);
        AssertEqual("dbo.TB_WKF_TASK", resolved[0].ObjectName, "Resolved OBJECT name");
        AssertEqual("dbo.TB_WKF_TASK_NODE", resolved[1].ObjectName, "Resolved PAGE hobt name");
        AssertEqual("dbo.TB_WKF_TASK_NODE", resolved[2].ObjectName, "Resolved KEY hobt name");
        AssertEqual("999999", resolved[3].ObjectName, "Fallback to raw ID when unresolved");
    }

    private static void TestConfigServiceLoadAndCreate()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"SqlLockMonitorTest_{Guid.NewGuid():N}");
        var configPath = Path.Combine(tempDir, "config.json");
        try
        {
            // Missing file -> creates default config.json
            var first = ConfigService.LoadOrCreate(configPath);
            Assert(first.CreatedDefaultFile, "Should create default config.json");
            Assert(first.WarningMessage is null, "Should have no warning");
            Assert(File.Exists(configPath), "config.json should exist on disk");
            AssertEqual("192.168.1.4", first.Config.ServerIp, "Default ServerIp");
            AssertEqual(1433, first.Config.Port, "Default Port");
            AssertEqual("administrator", first.Config.Username, "Default Username");
            AssertEqual("", first.Config.Password, "Default Password");
            AssertEqual("master", first.Config.Database, "Default Database");

            // Custom file -> loads custom values (with comments & trailing comma)
            File.WriteAllText(configPath, """
                {
                  // Custom server config
                  "server_ip": "10.0.0.8",
                  "port": 14330,
                  "username": "sa",
                  "password": "my-password",
                  "database": "ERP",
                  "trust_server_certificate": false,
                  "timeout_seconds": 25,
                  "only_blocking": true,
                  "filter_db": "OrderDB",
                }
                """);

            var second = ConfigService.LoadOrCreate(configPath);
            Assert(!second.CreatedDefaultFile, "Should not recreate existing config.json");
            Assert(second.WarningMessage is null, "Should parse custom config without warning");
            AssertEqual("10.0.0.8", second.Config.ServerIp, "Custom ServerIp");
            AssertEqual(14330, second.Config.Port, "Custom Port");
            AssertEqual("sa", second.Config.Username, "Custom Username");
            AssertEqual("my-password", second.Config.Password, "Custom Password");
            AssertEqual("ERP", second.Config.Database, "Custom Database");
            AssertEqual(false, second.Config.TrustServerCertificate, "Custom TrustServerCertificate");
            AssertEqual(25, second.Config.TimeoutSeconds, "Custom TimeoutSeconds");
            AssertEqual(true, second.Config.OnlyBlocking, "Custom OnlyBlocking");
            AssertEqual("OrderDB", second.Config.FilterDb, "Custom FilterDb");
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private static void TestConfigServiceMalformedFallback()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"SqlLockMonitorTest_{Guid.NewGuid():N}");
        var configPath = Path.Combine(tempDir, "config.json");
        try
        {
            Directory.CreateDirectory(tempDir);
            File.WriteAllText(configPath, "{ invalid json !!!");

            var result = ConfigService.LoadOrCreate(configPath);
            Assert(result.WarningMessage is not null, "Should return warning on invalid JSON");
            AssertEqual("192.168.1.4", result.Config.ServerIp, "Fallback ServerIp");
            AssertEqual(1433, result.Config.Port, "Fallback Port");
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private static void TestMainFormUi()
    {
        var defaultLoad = new ConfigLoadResult(new AppConfig(), "config.json", false, null);
        using var form = new MainForm(defaultLoad);
        Assert(form.Icon is not null && form.Icon.Width == 32 && form.Icon.Height == 32, "Custom DB app icon loaded");
        AssertEqual("SQL Server Table Lock 監控與解除工具", form.Text, "Form title");
        AssertEqual(1024, form.Width, "Form width");
        AssertEqual(640, form.Height, "Form height");
        AssertEqual(FormBorderStyle.Sizable, form.FormBorderStyle, "Resizable");

        var txtIp = FindControl<TextBox>(form, "txt_ip");
        var txtUser = FindControl<TextBox>(form, "txt_username");
        var txtPass = FindControl<TextBox>(form, "txt_password");
        var btnQuery = FindControl<Button>(form, "btn_query");
        var btnKill = FindControl<Button>(form, "btn_kill_selected");
        var chkBlocking = FindControl<CheckBox>(form, "chk_only_blocking");
        var txtFilterDb = FindControl<TextBox>(form, "txt_filter_db");
        var grid = FindControl<DataGridView>(form, "result_grid");

        AssertEqual("192.168.1.4", txtIp.Text, "Default IP");
        AssertEqual("administrator", txtUser.Text, "Default Username");
        AssertEqual("", txtPass.Text, "Default Password");
        AssertEqual('*', txtPass.PasswordChar, "Password mask");
        AssertEqual("查詢 Table Lock", btnQuery.Text, "Query button text");
        AssertEqual("刪除選取的 Lock (KILL)", btnKill.Text, "Kill button text");
        AssertEqual(false, btnKill.Enabled, "Kill button initially disabled");
        AssertEqual(false, chkBlocking.Checked, "Blocking filter default");
        AssertEqual("", txtFilterDb.Text, "DB filter default");

        AssertEqual(DataGridViewSelectionMode.FullRowSelect, grid.SelectionMode, "Selection mode");
        AssertEqual(false, grid.MultiSelect, "Single row selection");

        var expectedColumns = new (string Name, string Header, int Width)[]
        {
            ("session_id", "SPID", 70),
            ("blocking_session_id", "Blocker ID", 90),
            ("database_name", "資料庫", 140),
            ("object_name", "Table / Object ID", 180),
            ("resource_type", "資源類型", 90),
            ("lock_mode", "鎖定模式", 90),
            ("lock_status", "狀態", 80),
            ("login_name", "連線帳號", 120),
            ("host_name", "來源電腦", 120),
            ("sql_text", "執行中的 SQL", 300)
        };

        AssertEqual(expectedColumns.Length, grid.Columns.Count, "Column count");
        for (var i = 0; i < expectedColumns.Length; i++)
        {
            var col = grid.Columns[i];
            AssertEqual(expectedColumns[i].Name, col.Name, $"Col[{i}].Name");
            AssertEqual(expectedColumns[i].Header, col.HeaderText, $"Col[{i}].Header");
            AssertEqual(expectedColumns[i].Width, col.Width, $"Col[{i}].Width");
        }
    }

    private static void TestMainFormCustomConfig()
    {
        var cfg = new AppConfig
        {
            ServerIp = "10.20.30.40",
            Port = 2433,
            Username = "sa",
            Password = "pw!",
            Database = "master",
            OnlyBlocking = true,
            FilterDb = "SalesDB"
        };
        var load = new ConfigLoadResult(cfg, "config.json", false, null);
        using var form = new MainForm(load);

        AssertEqual("10.20.30.40", FindControl<TextBox>(form, "txt_ip").Text, "Custom IP");
        AssertEqual("sa", FindControl<TextBox>(form, "txt_username").Text, "Custom Username");
        AssertEqual("pw!", FindControl<TextBox>(form, "txt_password").Text, "Custom Password");
        AssertEqual(true, FindControl<CheckBox>(form, "chk_only_blocking").Checked, "Custom OnlyBlocking");
        AssertEqual("SalesDB", FindControl<TextBox>(form, "txt_filter_db").Text, "Custom FilterDb");
    }

    private static T FindControl<T>(Control root, string name) where T : Control
    {
        var matches = root.Controls.Find(name, searchAllChildren: true);
        Assert(matches.Length == 1 && matches[0] is T, $"Control '{name}' of type {typeof(T).Name} not found");
        return (T)matches[0];
    }
}
