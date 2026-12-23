using System.Net.Sockets;
using Microsoft.Data.SqlClient;

namespace SqlLockMonitor.Services;

public enum SqlErrorCategory
{
    ConnectionFailed,
    LoginFailed,
    PermissionDenied,
    SelfKillNotAllowed,
    ProcessNotActive,
    Unknown
}

public sealed record SqlErrorInfo(
    SqlErrorCategory Category,
    string Title,
    string UserMessage,
    string TechnicalDetail);

public static class SqlErrorClassifier
{
    private static readonly HashSet<int> LoginErrorNumbers = [18456, 18452, 18470];

    private static readonly HashSet<int> PermissionErrorNumbers =
    [
        229,   // SELECT/EXECUTE permission denied
        262,   // CREATE/ALTER permission denied
        297,   // User does not have permission to perform this action (e.g. VIEW SERVER STATE)
        300,   // VIEW SERVER STATE permission was denied
        6102,  // User does not have permission to use the KILL statement
        6115,  // KILL permission denied
        15247  // User does not have permission to perform this action
    ];

    private static readonly HashSet<int> ConnectionErrorNumbers =
    [
        -2,    // Execution / Connection Timeout Expired
        -1,    // Network-related or instance-specific error
        2,     // Named Pipes / Server not found
        40,    // Could not open a connection to SQL Server
        53,    // Network path was not found / Connection refused
        258,   // Wait operation timed out
        10060, // TCP connection timed out
        10061, // TCP connection actively refused
        11001  // Host not found
    ];

    public static SqlErrorInfo Classify(Exception ex)
    {
        if (ex is SqlException sqlEx)
        {
            return ClassifySqlError(sqlEx.Number, sqlEx.Message);
        }

        if (ex is TimeoutException || ex is SocketException ||
            ex.InnerException is TimeoutException || ex.InnerException is SocketException)
        {
            return new SqlErrorInfo(
                SqlErrorCategory.ConnectionFailed,
                "連線逾時或拒絕連線",
                "無法連線至 SQL Server，請檢查伺服器 IP / Instance、Port 1433 或防火牆狀態。",
                ex.Message);
        }

        return new SqlErrorInfo(
            SqlErrorCategory.Unknown,
            "執行錯誤",
            "作業執行時發生未預期的錯誤，請檢視詳細資訊。",
            ex.Message);
    }

    public static SqlErrorInfo ClassifySqlError(int errorNumber, string rawMessage)
    {
        var detail = $"SQL Error {errorNumber}: {rawMessage}";

        if (LoginErrorNumbers.Contains(errorNumber))
        {
            return new SqlErrorInfo(
                SqlErrorCategory.LoginFailed,
                "登入失敗",
                $"SQL Server 登入失敗（錯誤碼 {errorNumber}），請確認帳號或密碼是否正確。",
                detail);
        }

        if (PermissionErrorNumbers.Contains(errorNumber))
        {
            return new SqlErrorInfo(
                SqlErrorCategory.PermissionDenied,
                "權限不足",
                "目前帳號權限不足，無法完成此操作。\n" +
                "• 查詢 Lock 至少需具備 VIEW SERVER STATE 權限\n" +
                "• 刪除 Lock (KILL) 需具備 ALTER ANY CONNECTION 或 sysadmin 權限",
                detail);
        }

        if (ConnectionErrorNumbers.Contains(errorNumber))
        {
            return new SqlErrorInfo(
                SqlErrorCategory.ConnectionFailed,
                "連線逾時或拒絕連線",
                "無法連線至 SQL Server，請檢查伺服器 IP / Instance、Port 1433 或防火牆狀態。",
                detail);
        }

        if (errorNumber == 6104)
        {
            return new SqlErrorInfo(
                SqlErrorCategory.SelfKillNotAllowed,
                "禁止中斷自身連線",
                "禁止 KILL 自己目前的連線 (@@SPID)。",
                detail);
        }

        if (errorNumber == 6106)
        {
            return new SqlErrorInfo(
                SqlErrorCategory.ProcessNotActive,
                "連線已不存在",
                "指定的 SPID 已結束或目前並非作用中連線，請重新查詢以更新鎖定清單。",
                detail);
        }

        return new SqlErrorInfo(
            SqlErrorCategory.Unknown,
            "資料庫錯誤",
            $"執行 SQL 作業失敗（錯誤碼 {errorNumber}）。",
            detail);
    }
}
