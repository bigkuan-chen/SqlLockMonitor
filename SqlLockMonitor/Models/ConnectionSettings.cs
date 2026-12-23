using Microsoft.Data.SqlClient;

namespace SqlLockMonitor.Models;

public sealed class ConnectionSettings
{
    public string ServerIp { get; set; } = "192.168.1.4";
    public int Port { get; set; } = 1433;
    public string Username { get; set; } = "administrator";
    public string Password { get; set; } = string.Empty;
    public string Database { get; set; } = "master";
    public bool TrustServerCertificate { get; set; } = true;
    public int TimeoutSeconds { get; set; } = 10;

    public string BuildDataSource()
    {
        var server = (ServerIp ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(server))
        {
            throw new ArgumentException("請輸入伺服器 IP 或 Instance 名稱。", nameof(ServerIp));
        }

        // Named instance (e.g., 192.168.1.4\SQLEXPRESS) or explicit port with comma (e.g., 192.168.1.4,1433)
        if (server.Contains('\\') || server.Contains(','))
        {
            return server;
        }

        // Convert host:port (single colon with numeric port) to SQL Server syntax host,port
        var colonIndex = server.IndexOf(':');
        if (colonIndex > 0 && colonIndex == server.LastIndexOf(':'))
        {
            var portPart = server[(colonIndex + 1)..];
            if (int.TryParse(portPart, out var customPort) && customPort > 0 && customPort <= 65535)
            {
                return $"{server[..colonIndex]},{customPort}";
            }
        }

        return $"{server},{Port}";
    }

    public string BuildConnectionString()
    {
        var username = (Username ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(username))
        {
            throw new ArgumentException("請輸入登入帳號。", nameof(Username));
        }

        var builder = new SqlConnectionStringBuilder
        {
            DataSource = BuildDataSource(),
            InitialCatalog = string.IsNullOrWhiteSpace(Database) ? "master" : Database.Trim(),
            UserID = username,
            Password = Password ?? string.Empty,
            IntegratedSecurity = false,
            TrustServerCertificate = TrustServerCertificate,
            Encrypt = SqlConnectionEncryptOption.Optional,
            ConnectTimeout = TimeoutSeconds > 0 ? TimeoutSeconds : 10,
            ApplicationName = "SqlLockMonitor",
            Pooling = true
        };

        return builder.ConnectionString;
    }
}
