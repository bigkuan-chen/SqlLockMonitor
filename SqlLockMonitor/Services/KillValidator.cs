namespace SqlLockMonitor.Services;

public readonly record struct KillValidationResult(bool IsValid, string? ErrorMessage)
{
    public static KillValidationResult Valid() => new(true, null);
    public static KillValidationResult Invalid(string message) => new(false, message);
}

public static class KillValidator
{
    public const int SystemSessionMaxSpid = 50;

    public static KillValidationResult ValidateKillTarget(int targetSpid, int? currentConnectionSpid)
    {
        if (targetSpid <= 0)
        {
            return KillValidationResult.Invalid($"無效的 SPID：{targetSpid}。");
        }

        if (targetSpid <= SystemSessionMaxSpid)
        {
            return KillValidationResult.Invalid(
                $"禁止 KILL 系統背景程序 (SPID <= {SystemSessionMaxSpid})。選取的 SPID 為 {targetSpid}。");
        }

        if (currentConnectionSpid.HasValue && targetSpid == currentConnectionSpid.Value)
        {
            return KillValidationResult.Invalid(
                $"禁止 KILL 自己目前的連線 (@@SPID = {currentConnectionSpid.Value})。");
        }

        return KillValidationResult.Valid();
    }

    public static string BuildKillSql(int targetSpid)
    {
        var validation = ValidateKillTarget(targetSpid, null);
        if (!validation.IsValid)
        {
            throw new InvalidOperationException(validation.ErrorMessage);
        }

        return $"KILL {targetSpid};";
    }
}
