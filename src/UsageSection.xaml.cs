using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace QuotaBuddy;
public partial class UsageSection : UserControl
{
    private string accent = "#DE9B76";
    public UsageSection() { InitializeComponent(); }
    public string Title { get => Heading.Text; set => Heading.Text = value; }
    public string Accent { get => accent; set { accent = value; Heading.Foreground = Brush(value); } }
    private static SolidColorBrush Brush(string color) => new((Color)ColorConverter.ConvertFromString(color));
    public static string Percent(double? value) => value?.ToString("0.#", CultureInfo.GetCultureInfo("pt-BR")) + (value == null ? "—" : "%");
    public static string Age(TimeSpan span) => span.TotalSeconds < 60 ? "agora" : span.TotalMinutes < 60 ? $"há {(int)span.TotalMinutes}min" : span.TotalHours < 24 ? $"há {(int)span.TotalHours}h" : $"há {(int)span.TotalDays}d";
    private static string Duration(TimeSpan span) => span.TotalDays >= 1 ? $"{(int)span.TotalDays}d {span.Hours}h" : span.TotalHours >= 1 ? $"{(int)span.TotalHours}h {span.Minutes:00}min" : $"{Math.Max(1, (int)Math.Ceiling(span.TotalMinutes))}min";

    public void ShowSnapshot(Snapshot? snapshot, DateTimeOffset now, string? error)
    {
        Badge.Text = "DISPONÍVEL";
        ShowLimit(snapshot?.FiveHour, FivePct, FiveBar, FiveTrack, FiveReset, now);
        ShowLimit(snapshot?.SevenDay, WeekPct, WeekBar, WeekTrack, WeekReset, now);
        var limits = new[] { snapshot?.FiveHour, snapshot?.SevenDay }.OfType<Limit>().ToArray();
        bool stale = limits.Any(l => !UsageMath.IsFresh(l, now));
        Status.Text = error ?? (limits.Length == 0 ? "Aguardando leitura" : $"{(stale ? "Última leitura" : "Atualizado")} · {Age(now - limits.Min(l => l.ObservedAt))}");
        Status.ToolTip = Status.Text;
        Status.Foreground = Brush(error != null || stale ? "#D9AF6A" : "#A99F92");
    }
    public void ShowCombined(Limit? claudeFive, Limit? codexFive, Limit? claudeWeek, Limit? codexWeek, DateTimeOffset now)
    {
        Badge.Text = "MÉDIA · 50/50";
        var five = UsageMath.Combined(claudeFive, codexFive, now);
        var week = UsageMath.Combined(claudeWeek, codexWeek, now);
        Paint(five, FivePct, FiveBar, FiveTrack);
        Paint(week, WeekPct, WeekBar, WeekTrack);
        FiveReset.Text = five == null ? "Aguardando os dois" : "50% Claude + 50% Codex";
        WeekReset.Text = week == null ? "Aguardando os dois" : "50% Claude + 50% Codex";
        FiveReset.ToolTip = Detail(claudeFive, codexFive, now);
        WeekReset.ToolTip = Detail(claudeWeek, codexWeek, now);
        Status.Text = five != null && week != null ? "Índice de percentuais; cotas separadas." : "Precisa de leituras válidas de até 10 min.";
        Status.ToolTip = "Disponível combinado = (disponível Claude + disponível Codex) ÷ 2. Os serviços mantêm limites e horários de reset próprios.";
        Status.Foreground = Brush(five == null || week == null ? "#D9AF6A" : "#A99F92");
    }
    private static string Detail(Limit? a, Limit? b, DateTimeOffset now) => $"Claude: {Percent(UsageMath.Remaining(a, now))} disponível\nCodex: {Percent(UsageMath.Remaining(b, now))} disponível\nPeso: 50% cada. Leituras ausentes, antigas ou vencidas não entram no cálculo.";
    private void ShowLimit(Limit? limit, TextBlock text, Border bar, Border track, TextBlock reset, DateTimeOffset now)
    {
        var remaining = UsageMath.Remaining(limit, now);
        Paint(remaining, text, bar, track);
        bar.Opacity = UsageMath.IsFresh(limit, now) ? 1 : 0.45;
        if (remaining == null) { reset.Text = limit?.ResetsAt > 0 && limit.ResetsAt <= now.ToUnixTimeSeconds() ? "Aguardando novo reset" : "Não informado"; reset.ToolTip = null; return; }
        reset.Text = limit!.ResetsAt == 0 ? "Janela não iniciada" : "Renova em " + Duration(DateTimeOffset.FromUnixTimeSeconds(limit.ResetsAt) - now);
        reset.ToolTip = $"{limit.UsedPercentage:0.#}% consumido · {remaining:0.#}% disponível\nLeitura: {limit.ObservedAt.ToLocalTime():dd/MM HH:mm:ss}" + (limit.ResetsAt > 0 ? $"\nReset: {DateTimeOffset.FromUnixTimeSeconds(limit.ResetsAt).ToLocalTime():dd/MM HH:mm}" : "");
    }
    private void Paint(double? remaining, TextBlock text, Border bar, Border track)
    {
        text.Text = Percent(remaining);
        bar.Width = (track.ActualWidth > 0 ? track.ActualWidth : 154) * (remaining ?? 0) / 100;
        bar.Background = Brush(remaining <= 10 ? "#E18472" : remaining <= 25 ? "#D9B46C" : accent);
    }
}
