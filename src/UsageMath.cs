namespace QuotaBuddy;

public static class UsageMath
{
    public static bool IsValid(Limit? limit, DateTimeOffset now) => limit != null
        && double.IsFinite(limit.UsedPercentage) && limit.UsedPercentage is >= 0 and <= 100
        && limit.ResetsAt is >= 0 and <= 253402300799
        && (limit.ResetsAt == 0 || limit.ResetsAt > now.ToUnixTimeSeconds());

    public static bool IsFresh(Limit? limit, DateTimeOffset now) => IsValid(limit, now)
        && limit!.ObservedAt <= now.AddMinutes(1) && now - limit.ObservedAt <= TimeSpan.FromMinutes(10);

    public static double? Remaining(Limit? limit, DateTimeOffset now) => IsValid(limit, now) ? 100 - limit!.UsedPercentage : null;

    // An index of available percentages, not a pooled token or message allowance.
    public static double? Combined(Limit? claude, Limit? codex, DateTimeOffset now) =>
        IsFresh(claude, now) && IsFresh(codex, now)
            ? (Remaining(claude, now)!.Value + Remaining(codex, now)!.Value) / 2
            : null;
}
