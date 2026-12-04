using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace QuotaBuddy;
public partial class UsageSection : UserControl
{
    private string accent = "#DE9B76";
    public UsageSection() { InitializeComponent(); ApplyLanguage(); }
    public string Title { get => Heading.Text; set => Heading.Text = value; }
    public string Accent { get => accent; set { accent = value; Heading.Foreground = Brush(value); } }
    private static SolidColorBrush Brush(string color) => new((Color)ColorConverter.ConvertFromString(color));
    public static string Percent(double? value) => value?.ToString("0.#", Strings.Culture) + (value == null ? "—" : "%");
    public static string Age(TimeSpan span) => span.TotalSeconds < 60 ? Strings.T("just now", "agora")
        : span.TotalMinutes < 60 ? Strings.T($"{(int)span.TotalMinutes}min ago", $"há {(int)span.TotalMinutes}min")
        : span.TotalHours < 24 ? Strings.T($"{(int)span.TotalHours}h ago", $"há {(int)span.TotalHours}h")
        : Strings.T($"{(int)span.TotalDays}d ago", $"há {(int)span.TotalDays}d");
    private static string Duration(TimeSpan span) => span.TotalDays >= 1 ? $"{(int)span.TotalDays}d {span.Hours}h" : span.TotalHours >= 1 ? $"{(int)span.TotalHours}h {span.Minutes:00}min" : $"{Math.Max(1, (int)Math.Ceiling(span.TotalMinutes))}min";
    private static string Stamp(DateTimeOffset moment, bool seconds) => moment.ToLocalTime().ToString(Strings.T(seconds ? "MM/dd HH:mm:ss" : "MM/dd HH:mm", seconds ? "dd/MM HH:mm:ss" : "dd/MM HH:mm"), Strings.Culture);

    public void ApplyLanguage()
    {
        FiveLabel.Text = Strings.T("5 hours", "5 horas");
        WeekLabel.Text = Strings.T("Week", "Semana");
    }

    public void ShowSnapshot(Snapshot? snapshot, DateTimeOffset now, string? error)
    {
        Badge.Text = Strings.T("AVAILABLE", "DISPONÍVEL");
        ShowLimit(snapshot?.FiveHour, FivePct, FiveBar, FiveTrack, FiveReset, now);
        ShowLimit(snapshot?.SevenDay, WeekPct, WeekBar, WeekTrack, WeekReset, now);
        var limits = new[] { snapshot?.FiveHour, snapshot?.SevenDay }.OfType<Limit>().ToArray();
        bool stale = limits.Any(l => !UsageMath.IsFresh(l, now));
        Status.Text = error ?? (limits.Length == 0 ? Strings.T("Waiting for a reading", "Aguardando leitura") : $"{(stale ? Strings.T("Last reading", "Última leitura") : Strings.T("Updated", "Atualizado"))} · {Age(now - limits.Min(l => l.ObservedAt))}");
        Status.ToolTip = Status.Text;
        Status.Foreground = Brush(error != null || stale ? "#D9AF6A" : "#A99F92");
    }
    public void ShowCombined(Limit? claudeFive, Limit? codexFive, Limit? claudeWeek, Limit? codexWeek, DateTimeOffset now)
    {
        Badge.Text = Strings.T("AVERAGE · 50/50", "MÉDIA · 50/50");
        var five = UsageMath.Combined(claudeFive, codexFive, now);
        var week = UsageMath.Combined(claudeWeek, codexWeek, now);
        Paint(five, FivePct, FiveBar, FiveTrack);
        Paint(week, WeekPct, WeekBar, WeekTrack);
        FiveReset.Text = five == null ? Strings.T("Waiting for both", "Aguardando os dois") : "50% Claude + 50% Codex";
        WeekReset.Text = week == null ? Strings.T("Waiting for both", "Aguardando os dois") : "50% Claude + 50% Codex";
        FiveReset.ToolTip = Detail(claudeFive, codexFive, now);
        WeekReset.ToolTip = Detail(claudeWeek, codexWeek, now);
        Status.Text = five != null && week != null ? Strings.T("An index of percentages; quotas stay separate.", "Índice de percentuais; cotas separadas.") : Strings.T("Needs valid readings from the last 10 min.", "Precisa de leituras válidas de até 10 min.");
        Status.ToolTip = Strings.T("Combined available = (Claude available + Codex available) ÷ 2. Each service keeps its own limits and reset times.", "Disponível combinado = (disponível Claude + disponível Codex) ÷ 2. Os serviços mantêm limites e horários de reset próprios.");
        Status.Foreground = Brush(five == null || week == null ? "#D9AF6A" : "#A99F92");
    }
    private static string Detail(Limit? a, Limit? b, DateTimeOffset now) => Strings.T(
        $"Claude: {Percent(UsageMath.Remaining(a, now))} available\nCodex: {Percent(UsageMath.Remaining(b, now))} available\nWeight: 50% each. Missing, old or expired readings stay out of the maths.",
        $"Claude: {Percent(UsageMath.Remaining(a, now))} disponível\nCodex: {Percent(UsageMath.Remaining(b, now))} disponível\nPeso: 50% cada. Leituras ausentes, antigas ou vencidas não entram no cálculo.");
    private void ShowLimit(Limit? limit, TextBlock text, Border bar, Border track, TextBlock reset, DateTimeOffset now)
    {
        var remaining = UsageMath.Remaining(limit, now);
        Paint(remaining, text, bar, track);
        bar.Opacity = UsageMath.IsFresh(limit, now) ? 1 : 0.45;
        if (remaining == null) { reset.Text = limit?.ResetsAt > 0 && limit.ResetsAt <= now.ToUnixTimeSeconds() ? Strings.T("Waiting for a new reset", "Aguardando novo reset") : Strings.T("Not reported", "Não informado"); reset.ToolTip = null; return; }
        reset.Text = limit!.ResetsAt == 0 ? Strings.T("Window not started", "Janela não iniciada") : Strings.T("Renews in ", "Renova em ") + Duration(DateTimeOffset.FromUnixTimeSeconds(limit.ResetsAt) - now);
        reset.ToolTip = Strings.T(
            $"{limit.UsedPercentage:0.#}% used · {remaining:0.#}% available\nReading: {Stamp(limit.ObservedAt, true)}",
            $"{limit.UsedPercentage:0.#}% consumido · {remaining:0.#}% disponível\nLeitura: {Stamp(limit.ObservedAt, true)}")
            + (limit.ResetsAt > 0 ? Strings.T($"\nReset: {Stamp(DateTimeOffset.FromUnixTimeSeconds(limit.ResetsAt), false)}", $"\nReset: {Stamp(DateTimeOffset.FromUnixTimeSeconds(limit.ResetsAt), false)}") : "");
    }
    private void Paint(double? remaining, TextBlock text, Border bar, Border track)
    {
        text.Text = Percent(remaining);
        bar.Width = (track.ActualWidth > 0 ? track.ActualWidth : 154) * (remaining ?? 0) / 100;
        bar.Background = Brush(remaining <= 10 ? "#E18472" : remaining <= 25 ? "#D9B46C" : accent);
    }
}
