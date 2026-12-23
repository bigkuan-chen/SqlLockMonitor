using SqlLockMonitor.Models;

namespace SqlLockMonitor.Services;

public static class LockFilter
{
    public static HashSet<int> GetBlockerSessionIds(IEnumerable<LockRecord> records)
    {
        var blockers = new HashSet<int>();
        foreach (var record in records)
        {
            if (record.BlockingSessionId > 0)
            {
                blockers.Add(record.BlockingSessionId);
            }
        }

        return blockers;
    }

    public static List<LockRecord> Apply(
        IReadOnlyList<LockRecord> allRecords,
        bool onlyBlocking,
        string? databaseFilter)
    {
        if (allRecords.Count == 0)
        {
            return [];
        }

        var blockerIds = onlyBlocking ? GetBlockerSessionIds(allRecords) : null;
        var dbKeyword = (databaseFilter ?? string.Empty).Trim();
        var hasDbFilter = dbKeyword.Length > 0;

        var result = new List<LockRecord>(allRecords.Count);
        foreach (var record in allRecords)
        {
            if (onlyBlocking)
            {
                var isBlockingRelated =
                    record.IsWaiting ||
                    record.BlockingSessionId > 0 ||
                    (blockerIds is not null && blockerIds.Contains(record.SessionId));

                if (!isBlockingRelated)
                {
                    continue;
                }
            }

            if (hasDbFilter &&
                record.DatabaseName.IndexOf(dbKeyword, StringComparison.OrdinalIgnoreCase) < 0)
            {
                continue;
            }

            result.Add(record);
        }

        return result;
    }
}
