using QuotaBuddy;
using System.Text.Json;

int passed = 0;
void Check(bool ok, string name) { if (!ok) throw new Exception("FAIL: " + name); Console.WriteLine("PASS: " + name); passed++; }
var now = DateTimeOffset.UtcNow;
var reset = now.AddHours(3).ToUnixTimeSeconds();
Limit L(double used, long? end = null, DateTimeOffset? date = null) => new(used, end ?? reset, date ?? now);
object W(double used, int duration) => new { usedPercent = used, windowDurationMins = duration, resetsAt = reset };
Snapshot Parse(object value) => CodexUsageFetcher.Parse(JsonSerializer.SerializeToElement(value), now);
Check(UsageMath.Remaining(L(17), now) == 83, "used to remaining");
Check(UsageMath.Combined(L(20), L(60), now) == 60, "50/50: 80 + 40 -> 60");
Check(UsageMath.Combined(L(100), L(0), now) == 50, "zero remaining is a valid component");
Check(UsageMath.Combined(null, L(0), now) == null, "missing is not zero");
Check(UsageMath.Combined(L(20, reset, now.AddMinutes(-11)), L(20), now) == null, "old readings excluded");
Check(UsageMath.Combined(L(20, now.ToUnixTimeSeconds()), L(20), now) == null, "expired windows excluded");
Check(UsageMath.Combined(L(20, reset, now.AddMinutes(5)), L(20), now) == null, "future timestamps excluded");
Check(UsageMath.Remaining(L(double.NaN), now) == null && UsageMath.Remaining(L(101), now) == null, "invalid percentages excluded");
Check(UsageMath.Combined(L(0, 0), L(0), now) == 100, "Claude unstarted window supported");
var both = Parse(new { rateLimits = new { limitId = "codex", primary = W(11, 300), secondary = W(32, 10080) } });
Check(both.FiveHour?.UsedPercentage == 11 && both.SevenDay?.UsedPercentage == 32, "two Codex windows");
var swapped = Parse(new { rateLimits = new { primary = W(32, 10080), secondary = W(11, 300) } });
Check(swapped.FiveHour?.UsedPercentage == 11 && swapped.SevenDay?.UsedPercentage == 32, "windows matched by duration");
var missing = Parse(new { rateLimits = new { primary = W(32, 10080), secondary = (object?)null } });
Check(missing.FiveHour == null && missing.SevenDay != null, "weekly-only account stays partial");
var multi = Parse(new { rateLimits = new { primary = W(90, 300) }, rateLimitsByLimitId = new { codex = new { primary = W(12, 300) }, other = new { primary = W(99, 300) } } });
Check(multi.FiveHour?.UsedPercentage == 12, "explicit Codex bucket preferred");
try { Parse(new { rateLimits = new { primary = W(10, 300) }, rateLimitsByLimitId = new { other = new { primary = W(99, 300) } } }); Check(false, "wrong bucket rejected"); } catch (FetchException) { Check(true, "wrong bucket rejected"); }
try { Parse(new { rateLimits = new { primary = W(10, 60) } }); Check(false, "unsupported duration rejected"); } catch (FetchException) { Check(true, "unsupported duration rejected"); }
var nullPercent = Parse(new { rateLimits = new { primary = new { usedPercent = (double?)null, windowDurationMins = 300, resetsAt = reset }, secondary = W(20, 10080) } });
Check(nullPercent.FiveHour == null, "null percentage unavailable");
var capped = Parse(new { rateLimits = new { primary = W(105, 300) } });
Check(UsageMath.Remaining(capped.FiveHour, now) == 0, "exceeded Codex limit clamps to no remaining");
var claude = UsageFetcher.Parse(JsonSerializer.Serialize(new { five_hour = new { utilization = 17, resets_at = now.AddHours(3).ToString("O") }, seven_day = new { utilization = 47, resets_at = now.AddDays(3).ToString("O") } }), now);
Check(claude.Five?.UsedPercentage == 17 && claude.Week?.UsedPercentage == 47, "existing Claude parser retained");
Console.WriteLine($"{passed} checks passed.");
if (args.Length == 2 && args[0] == "--live-codex") {
    var directory = Path.GetFullPath(args[1]); Directory.CreateDirectory(directory);
    await new CodexUsageFetcher(directory).FetchAsync();
    Console.WriteLine(File.ReadAllText(Path.Combine(directory, "codex-usage.json")));
}
