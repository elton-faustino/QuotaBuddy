namespace QuotaBuddy;
public record Preferences(double Left, double Top, bool Compact, bool Pinned, double? WindowOpacity = null, string? Language = null);
public record Limit(double UsedPercentage, long ResetsAt, DateTimeOffset ObservedAt);
public record Snapshot(int Schema, Limit? FiveHour, Limit? SevenDay, DateTimeOffset? LastEventAt, string? Version);
