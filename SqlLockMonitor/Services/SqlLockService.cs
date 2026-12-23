using System.Data;
using Microsoft.Data.SqlClient;
using SqlLockMonitor.Models;

namespace SqlLockMonitor.Services;

public sealed record LockQueryResult(
    List<LockRecord> Records,
    int CurrentSpid,
    DateTime QueriedAt);

public sealed class SqlLockService
{
    public const string QueryLocksSql = """
        SELECT
            tl.request_session_id AS session_id,
            ISNULL(r.blocking_session_id, 0) AS blocking_session_id,
            DB_NAME(tl.resource_database_id) AS database_name,
            CAST(tl.resource_associated_entity_id AS VARCHAR(50)) AS object_name,
            tl.resource_type,
            tl.request_mode AS lock_mode,
            tl.request_status AS lock_status,
            s.login_name,
            s.host_name,
            SUBSTRING(st.text, 1, 500) AS sql_text
        FROM sys.dm_tran_locks tl
        LEFT JOIN sys.dm_exec_sessions s
            ON tl.request_session_id = s.session_id
        LEFT JOIN sys.dm_exec_requests r
            ON tl.request_session_id = r.session_id
        OUTER APPLY sys.dm_exec_sql_text(r.sql_handle) st
        WHERE tl.resource_type IN ('OBJECT', 'PAGE', 'KEY')
        ORDER BY
            CASE WHEN tl.request_status = 'WAIT' THEN 0 ELSE 1 END,
            tl.request_session_id;
        """;

    public async Task<LockQueryResult> QueryLocksAsync(
        ConnectionSettings settings,
        CancellationToken cancellationToken = default)
    {
        var connectionString = settings.BuildConnectionString();
        var commandTimeout = Math.Max(settings.TimeoutSeconds, 10);

        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);

        var currentSpid = await GetCurrentSpidAsync(connection, commandTimeout, cancellationToken);

        var records = new List<LockRecord>();
        {
            await using var cmd = new SqlCommand(QueryLocksSql, connection)
            {
                CommandType = CommandType.Text,
                CommandTimeout = commandTimeout
            };

            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                records.Add(new LockRecord
                {
                    SessionId = reader.IsDBNull(0) ? 0 : Convert.ToInt32(reader.GetValue(0)),
                    BlockingSessionId = reader.IsDBNull(1) ? 0 : Convert.ToInt32(reader.GetValue(1)),
                    DatabaseName = reader.IsDBNull(2) ? string.Empty : reader.GetString(2),
                    ObjectName = reader.IsDBNull(3) ? string.Empty : reader.GetString(3),
                    ResourceType = reader.IsDBNull(4) ? string.Empty : reader.GetString(4).Trim(),
                    LockMode = reader.IsDBNull(5) ? string.Empty : reader.GetString(5).Trim(),
                    LockStatus = reader.IsDBNull(6) ? string.Empty : reader.GetString(6).Trim(),
                    LoginName = reader.IsDBNull(7) ? string.Empty : reader.GetString(7).Trim(),
                    HostName = reader.IsDBNull(8) ? string.Empty : reader.GetString(8).Trim(),
                    SqlText = reader.IsDBNull(9) ? string.Empty : reader.GetString(9).Trim()
                });
            }
        }

        var resolvedRecords = await ObjectNameResolver.ResolveAsync(
            connection,
            records,
            commandTimeout,
            cancellationToken);

        return new LockQueryResult(resolvedRecords, currentSpid, DateTime.Now);
    }

    public async Task KillSessionAsync(
        ConnectionSettings settings,
        int targetSpid,
        int? lastQuerySpid,
        CancellationToken cancellationToken = default)
    {
        var preCheck = KillValidator.ValidateKillTarget(targetSpid, lastQuerySpid);
        if (!preCheck.IsValid)
        {
            throw new InvalidOperationException(preCheck.ErrorMessage);
        }

        var connectionString = settings.BuildConnectionString();
        var commandTimeout = Math.Max(settings.TimeoutSeconds, 10);

        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);

        var liveSpid = await GetCurrentSpidAsync(connection, commandTimeout, cancellationToken);
        var liveCheck = KillValidator.ValidateKillTarget(targetSpid, liveSpid);
        if (!liveCheck.IsValid)
        {
            throw new InvalidOperationException(liveCheck.ErrorMessage);
        }

        var killSql = KillValidator.BuildKillSql(targetSpid);
        await using var cmd = new SqlCommand(killSql, connection)
        {
            CommandType = CommandType.Text,
            CommandTimeout = commandTimeout
        };

        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<int> GetCurrentSpidAsync(
        SqlConnection connection,
        int commandTimeout,
        CancellationToken cancellationToken)
    {
        await using var spidCmd = new SqlCommand("SELECT CAST(@@SPID AS INT);", connection)
        {
            CommandType = CommandType.Text,
            CommandTimeout = commandTimeout
        };

        var result = await spidCmd.ExecuteScalarAsync(cancellationToken);
        return result is null or DBNull ? 0 : Convert.ToInt32(result);
    }
}
