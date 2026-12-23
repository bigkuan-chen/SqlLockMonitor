using System.Text.Json.Serialization;

namespace SqlLockMonitor.Models;

public sealed class AppConfig
{
    [JsonPropertyName("server_ip")]
    public string ServerIp { get; set; } = "192.168.1.4";

    [JsonPropertyName("port")]
    public int Port { get; set; } = 1433;

    [JsonPropertyName("username")]
    public string Username { get; set; } = "administrator";

    [JsonPropertyName("password")]
    public string Password { get; set; } = string.Empty;

    [JsonPropertyName("database")]
    public string Database { get; set; } = "master";

    [JsonPropertyName("trust_server_certificate")]
    public bool TrustServerCertificate { get; set; } = true;

    [JsonPropertyName("timeout_seconds")]
    public int TimeoutSeconds { get; set; } = 10;

    [JsonPropertyName("only_blocking")]
    public bool OnlyBlocking { get; set; } = false;

    [JsonPropertyName("filter_db")]
    public string FilterDb { get; set; } = string.Empty;

    public void Normalize()
    {
        ServerIp = (ServerIp ?? string.Empty).Trim();
        if (Port <= 0 || Port > 65535)
        {
            Port = 1433;
        }

        Username = (Username ?? string.Empty).Trim();
        Password ??= string.Empty;
        Database = string.IsNullOrWhiteSpace(Database) ? "master" : Database.Trim();

        if (TimeoutSeconds <= 0)
        {
            TimeoutSeconds = 10;
        }

        FilterDb = (FilterDb ?? string.Empty).Trim();
    }
}
