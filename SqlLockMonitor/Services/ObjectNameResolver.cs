using System.Data;
using System.Text;
using Microsoft.Data.SqlClient;
using SqlLockMonitor.Models;

namespace SqlLockMonitor.Services;

public static class ObjectNameResolver
{
    private const int MaxIdsPerBatch = 500;

    public readonly record struct LookupKey(string DatabaseName, bool IsHobt, long EntityId);

    private sealed class LookupKeyComparer : IEqualityComparer<LookupKey>
    {
        public static readonly LookupKeyComparer Instance = new();

        public bool Equals(LookupKey x, LookupKey y) =>
            x.IsHobt == y.IsHobt &&
            x.EntityId == y.EntityId &&
            string.Equals(x.DatabaseName, y.DatabaseName, StringComparison.OrdinalIgnoreCase);

        public int GetHashCode(LookupKey obj) =>
            HashCode.Combine(
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.DatabaseName),
                obj.IsHobt,
                obj.EntityId);
    }

    public static string QuoteSqlIdentifier(string identifier)
    {
        return $"[{identifier.Replace("]", "]]", StringComparison.Ordinal)}]";
    }

    public static bool TryGetLookupKey(LockRecord record, out LookupKey key)
    {
        key = default;

        if (string.IsNullOrWhiteSpace(record.DatabaseName) ||
            string.IsNullOrWhiteSpace(record.ObjectName) ||
            !long.TryParse(record.ObjectName.Trim(), out var entityId) ||
            entityId == 0)
        {
            return false;
        }

        if (string.Equals(record.ResourceType, "OBJECT", StringComparison.OrdinalIgnoreCase))
        {
            if (entityId < int.MinValue || entityId > int.MaxValue)
            {
                return false;
            }

            key = new LookupKey(record.DatabaseName.Trim(), IsHobt: false, entityId);
            return true;
        }

        if (string.Equals(record.ResourceType, "PAGE", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(record.ResourceType, "KEY", StringComparison.OrdinalIgnoreCase))
        {
            if (entityId < 0)
            {
                return false;
            }

            key = new LookupKey(record.DatabaseName.Trim(), IsHobt: true, entityId);
            return true;
        }

        return false;
    }

    public static string BuildBatchLookupSql(
        string databaseName,
        IReadOnlyList<int> objectIds,
        IReadOnlyList<long> hobtIds)
    {
        var quotedDb = QuoteSqlIdentifier(databaseName);
        var sb = new StringBuilder();
        sb.AppendLine("SET LOCK_TIMEOUT 2000;");

        var hasObjectIds = objectIds.Count > 0;
        var hasHobtIds = hobtIds.Count > 0;

        if (hasObjectIds)
        {
            sb.AppendLine("SELECT");
            sb.AppendLine("    CAST(0 AS TINYINT) AS is_hobt,");
            sb.AppendLine("    CAST(o.object_id AS BIGINT) AS entity_id,");
            sb.AppendLine("    CASE WHEN s.name IS NOT NULL AND s.name <> N'' THEN s.name + N'.' + o.name ELSE o.name END AS full_name");
            sb.AppendLine($"FROM {quotedDb}.sys.all_objects o WITH (NOLOCK)");
            sb.AppendLine($"LEFT JOIN {quotedDb}.sys.schemas s WITH (NOLOCK)");
            sb.AppendLine("    ON o.schema_id = s.schema_id");
            sb.Append("WHERE o.object_id IN (");
            for (var i = 0; i < objectIds.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append("@o").Append(i);
            }
            sb.AppendLine(")");
        }

        if (hasObjectIds && hasHobtIds)
        {
            sb.AppendLine("UNION");
        }

        if (hasHobtIds)
        {
            sb.AppendLine("SELECT");
            sb.AppendLine("    CAST(1 AS TINYINT) AS is_hobt,");
            sb.AppendLine("    p.hobt_id AS entity_id,");
            sb.AppendLine("    CASE WHEN s.name IS NOT NULL AND s.name <> N'' THEN s.name + N'.' + o.name ELSE o.name END AS full_name");
            sb.AppendLine($"FROM {quotedDb}.sys.partitions p WITH (NOLOCK)");
            sb.AppendLine($"INNER JOIN {quotedDb}.sys.all_objects o WITH (NOLOCK)");
            sb.AppendLine("    ON p.object_id = o.object_id");
            sb.AppendLine($"LEFT JOIN {quotedDb}.sys.schemas s WITH (NOLOCK)");
            sb.AppendLine("    ON o.schema_id = s.schema_id");
            sb.Append("WHERE p.hobt_id IN (");
            for (var i = 0; i < hobtIds.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append("@h").Append(i);
            }
            sb.AppendLine(")");
        }

        sb.AppendLine(";");
        sb.AppendLine("SET LOCK_TIMEOUT -1;");
        return sb.ToString();
    }

    public static async Task<List<LockRecord>> ResolveAsync(
        SqlConnection connection,
        List<LockRecord> records,
        int commandTimeout,
        CancellationToken cancellationToken = default)
    {
        if (records.Count == 0)
        {
            return records;
        }

        var groupedByDb = new Dictionary<string, (HashSet<int> ObjectIds, HashSet<long> HobtIds)>(
            StringComparer.OrdinalIgnoreCase);

        foreach (var record in records)
        {
            if (!TryGetLookupKey(record, out var key))
            {
                continue;
            }

            if (!groupedByDb.TryGetValue(key.DatabaseName, out var bucket))
            {
                bucket = (new HashSet<int>(), new HashSet<long>());
                groupedByDb[key.DatabaseName] = bucket;
            }

            if (key.IsHobt)
            {
                bucket.HobtIds.Add(key.EntityId);
            }
            else
            {
                bucket.ObjectIds.Add((int)key.EntityId);
            }
        }

        if (groupedByDb.Count == 0)
        {
            return records;
        }

        var resolvedMap = new Dictionary<LookupKey, string>(LookupKeyComparer.Instance);

        foreach (var (dbName, (objectIdSet, hobtIdSet)) in groupedByDb)
        {
            var objectIdBatches = Chunk(objectIdSet.ToList(), MaxIdsPerBatch);
            var hobtIdBatches = Chunk(hobtIdSet.ToList(), MaxIdsPerBatch);
            var batchCount = Math.Max(objectIdBatches.Count, hobtIdBatches.Count);

            for (var i = 0; i < batchCount; i++)
            {
                var objBatch = i < objectIdBatches.Count ? objectIdBatches[i] : Array.Empty<int>();
                var hobtBatch = i < hobtIdBatches.Count ? hobtIdBatches[i] : Array.Empty<long>();

                try
                {
                    var sql = BuildBatchLookupSql(dbName, objBatch, hobtBatch);
                    await using var cmd = new SqlCommand(sql, connection)
                    {
                        CommandType = CommandType.Text,
                        CommandTimeout = Math.Min(Math.Max(commandTimeout, 5), 10)
                    };

                    for (var idx = 0; idx < objBatch.Count; idx++)
                    {
                        cmd.Parameters.Add($"@o{idx}", SqlDbType.Int).Value = objBatch[idx];
                    }

                    for (var idx = 0; idx < hobtBatch.Count; idx++)
                    {
                        cmd.Parameters.Add($"@h{idx}", SqlDbType.BigInt).Value = hobtBatch[idx];
                    }

                    await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
                    while (await reader.ReadAsync(cancellationToken))
                    {
                        if (reader.IsDBNull(0) || reader.IsDBNull(1) || reader.IsDBNull(2))
                        {
                            continue;
                        }

                        var isHobt = Convert.ToInt32(reader.GetValue(0)) == 1;
                        var entityId = Convert.ToInt64(reader.GetValue(1));
                        var fullName = reader.GetString(2).Trim();
                        if (!string.IsNullOrEmpty(fullName))
                        {
                            resolvedMap[new LookupKey(dbName, isHobt, entityId)] = fullName;
                        }
                    }
                }
                catch (SqlException)
                {
                    // If the user lacks metadata permissions in this database, the DB is offline/restoring,
                    // or a Sch-M lock triggers LOCK_TIMEOUT, gracefully fall back to the raw numeric ID.
                    break;
                }
            }
        }

        return ApplyResolvedNames(records, resolvedMap);
    }

    public static List<LockRecord> ApplyResolvedNames(
        List<LockRecord> records,
        IReadOnlyDictionary<LookupKey, string> resolvedMap)
    {
        if (resolvedMap.Count == 0)
        {
            return records;
        }

        var result = new List<LockRecord>(records.Count);
        foreach (var record in records)
        {
            if (TryGetLookupKey(record, out var key) &&
                resolvedMap.TryGetValue(key, out var resolvedName) &&
                !string.IsNullOrWhiteSpace(resolvedName))
            {
                result.Add(new LockRecord
                {
                    SessionId = record.SessionId,
                    BlockingSessionId = record.BlockingSessionId,
                    DatabaseName = record.DatabaseName,
                    ObjectName = resolvedName,
                    ResourceType = record.ResourceType,
                    LockMode = record.LockMode,
                    LockStatus = record.LockStatus,
                    LoginName = record.LoginName,
                    HostName = record.HostName,
                    SqlText = record.SqlText
                });
            }
            else
            {
                result.Add(record);
            }
        }

        return result;
    }

    private static List<IReadOnlyList<T>> Chunk<T>(List<T> items, int batchSize)
    {
        var batches = new List<IReadOnlyList<T>>();
        for (var i = 0; i < items.Count; i += batchSize)
        {
            var count = Math.Min(batchSize, items.Count - i);
            batches.Add(items.GetRange(i, count));
        }

        return batches;
    }
}
