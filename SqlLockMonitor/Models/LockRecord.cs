namespace SqlLockMonitor.Models;

public sealed class LockRecord
{
    public int SessionId { get; init; }
    public int BlockingSessionId { get; init; }
    public string DatabaseName { get; init; } = string.Empty;
    public string ObjectName { get; init; } = string.Empty;
    public string ResourceType { get; init; } = string.Empty;
    public string LockMode { get; init; } = string.Empty;
    public string LockStatus { get; init; } = string.Empty;
    public string LoginName { get; init; } = string.Empty;
    public string HostName { get; init; } = string.Empty;
    public string SqlText { get; init; } = string.Empty;

    public bool IsWaiting => string.Equals(LockStatus, "WAIT", StringComparison.OrdinalIgnoreCase);

    public string SqlTextSingleLine =>
        string.IsNullOrWhiteSpace(SqlText)
            ? string.Empty
            : string.Join(' ', SqlText.Split(['\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries)).Trim();
}
