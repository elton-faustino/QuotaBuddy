using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;

namespace QuotaBuddy;
public partial class MainWindow : Window
{
    private readonly string dataDir;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private bool compact;
    private int ticks;
    private Snapshot? snapshot;
    private Snapshot? codexSnapshot;
    private readonly CodexUsageFetcher codexFetcher;
    private bool codexFetching;
    private string? codexError;
    private DateTime nextCodexFetch = DateTime.MinValue;
    private readonly CancellationTokenSource lifetime = new();
    private readonly bool offline = Environment.GetEnvironmentVariable("QUOTA_BUDDY_OFFLINE") == "1";
    private MenuItem pinMenu = null!;
    private MenuItem startupMenu = null!;
    private Slider opacitySlider = null!;
    private TextBlock opacityLabel = null!;
    private bool restoringPreferences;
    private readonly UsageFetcher fetcher;
    private static readonly TimeSpan PollInterval = TimeSpan.FromMinutes(5);
    private DateTime nextFetch = DateTime.MinValue;
    private TimeSpan backoff = PollInterval;
    private bool fetching;
    private string? fetchError;
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true, WriteIndented = true };
    private static SolidColorBrush Brush(string color) => new((Color)ColorConverter.ConvertFromString(color));

    public MainWindow(string directory)
    {
        dataDir = directory;
        fetcher = new UsageFetcher(directory);
        codexFetcher = new CodexUsageFetcher(directory);
        InitializeComponent();
        LoadLanguage();
        ApplyLanguage();
        Loaded += (_, _) => { RestorePosition(); Update(); timer.Start(); };
        timer.Tick += (_, _) => { if (!offline && !fetching && DateTime.UtcNow >= nextFetch) _ = FetchUsage(); if (!offline && !codexFetching && DateTime.UtcNow >= nextCodexFetch) _ = FetchCodexUsage(); Update(); if (++ticks % 3 == 0) Blink(); };
        Closing += (_, _) => { timer.Stop(); lifetime.Cancel(); SavePosition(); };
        MouseRightButtonUp += (_, _) => { ContextMenu.IsOpen = true; };
    }

    private void BuildMenu()
    {
        var menu = new ContextMenu();
        var refresh = new MenuItem { Header = Strings.T("Refresh now", "Atualizar agora") };
        refresh.Click += (_, _) => { if (!offline && !fetching) _ = FetchUsage(); if (!offline && !codexFetching) _ = FetchCodexUsage(); };
        menu.Items.Add(refresh);
        var expand = new MenuItem { Header = Strings.T("Open / collapse", "Abrir / recolher") };
        expand.Click += (_, _) => SetCompact(!compact);
        menu.Items.Add(expand);
        pinMenu = new MenuItem { Header = Strings.T("Always on top", "Sempre visível"), IsCheckable = true, IsChecked = Topmost };
        pinMenu.Click += (_, _) => SetPinned(pinMenu.IsChecked);
        menu.Items.Add(pinMenu);
        opacityLabel = new TextBlock { Text = Strings.T("Opacity", "Opacidade") + $" · {Opacity * 100:0}%", Margin = new Thickness(0, 0, 0, 6) };
        opacitySlider = new Slider {
            Minimum = 20, Maximum = 100, Value = 100,
            TickFrequency = 5, SmallChange = 5, LargeChange = 10,
            IsSnapToTickEnabled = true, Width = 200,
            ToolTip = Strings.T("20%: most transparent · 100%: fully opaque", "20%: mais transparente · 100%: totalmente opaco")
        };
        System.Windows.Automation.AutomationProperties.SetName(opacitySlider, Strings.T("Widget opacity", "Opacidade do widget"));
        opacitySlider.Value = Opacity * 100;
        opacitySlider.ValueChanged += (_, e) => SetWidgetOpacity(e.NewValue / 100);
        var opacityPanel = new StackPanel { Margin = new Thickness(0, 6, 0, 6) };
        opacityPanel.Children.Add(opacityLabel);
        opacityPanel.Children.Add(opacitySlider);
        menu.Items.Add(new MenuItem { Header = opacityPanel, StaysOpenOnClick = true });
        startupMenu = new MenuItem { Header = Strings.T("Start with Windows", "Iniciar com o Windows"), IsCheckable = true };
        using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
            startupMenu.IsChecked = key?.GetValue("QuotaBuddy") is string;
        startupMenu.Click += (_, _) => {
            try {
                using var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
                if (startupMenu.IsChecked) key.SetValue("QuotaBuddy", "\"" + Environment.ProcessPath + "\"");
                else key.DeleteValue("QuotaBuddy", false);
            } catch { startupMenu.IsChecked = !startupMenu.IsChecked; MessageBox.Show(Strings.T("Could not change the automatic start.", "Não foi possível alterar a inicialização automática."), "QuotaBuddy"); }
        };
        menu.Items.Add(startupMenu);
        var language = new MenuItem { Header = Strings.T("Language", "Idioma") };
        foreach (var option in new[] { AppLanguage.English, AppLanguage.Portuguese })
        {
            var item = new MenuItem { Header = option == AppLanguage.English ? "English" : "Português", IsCheckable = true, IsChecked = Strings.Current == option };
            var chosen = option;
            item.Click += (_, _) => SetLanguage(chosen);
            language.Items.Add(item);
        }
        menu.Items.Add(language);
        menu.Items.Add(new Separator());
        var usage = new MenuItem { Header = Strings.T("Open Claude usage", "Abrir uso no Claude") }; usage.Click += OpenUsage; menu.Items.Add(usage);
        var codexUsage = new MenuItem { Header = Strings.T("Open Codex usage", "Abrir uso do Codex") }; codexUsage.Click += (_, _) => Launch("https://chatgpt.com/codex/settings/usage"); menu.Items.Add(codexUsage);
        var folder = new MenuItem { Header = Strings.T("Open data folder", "Abrir pasta de dados") }; folder.Click += (_, _) => Launch(dataDir); menu.Items.Add(folder);
        var close = new MenuItem { Header = Strings.T("Close", "Fechar") }; close.Click += CloseWidget; menu.Items.Add(close);
        ContextMenu = menu;
    }

    private async Task FetchUsage()
    {
        fetching = true;
        try
        {
            await fetcher.FetchAsync(lifetime.Token);
            fetchError = null;
            backoff = PollInterval;
            nextFetch = DateTime.UtcNow + PollInterval;
        }
        catch (FetchException ex)
        {
            fetchError = ex.Message;
            if (ex.RateLimited) { backoff = TimeSpan.FromTicks(Math.Min(backoff.Ticks * 2, TimeSpan.FromMinutes(30).Ticks)); nextFetch = DateTime.UtcNow + backoff; }
            else nextFetch = DateTime.UtcNow + (ex.RetryIn ?? PollInterval);
        }
        catch (Exception)
        {
            fetchError = Strings.T("Unexpected failure while reading usage. Trying again.", "Falha inesperada ao consultar o uso. Tentando de novo.");
            nextFetch = DateTime.UtcNow + PollInterval;
        }
        finally
        {
            fetching = false;
            Update();
        }
    }

    private async Task FetchCodexUsage()
    {
        codexFetching = true;
        try { await codexFetcher.FetchAsync(lifetime.Token); codexError = null; }
        catch (FetchException ex) { codexError = ex.Message; }
        catch { codexError = Strings.T("Could not read Codex. Keeping the last reading.", "Falha ao consultar o Codex. Mantendo a última leitura."); }
        finally { codexFetching = false; nextCodexFetch = DateTime.UtcNow + PollInterval; if (!lifetime.IsCancellationRequested) Update(); }
    }

    private Snapshot? ReadSnapshot(string name, Snapshot? previous, out bool failed)
    {
        failed = false;
        var file = Path.Combine(dataDir, name);
        if (!File.Exists(file)) return null;
        try {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var next = JsonSerializer.Deserialize<Snapshot>(stream, JsonOptions);
            if (next?.Schema != 1) throw new InvalidDataException();
            return next;
        } catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or InvalidDataException) { failed = true; return previous; }
    }

    private void Update()
    {
        snapshot = ReadSnapshot("usage.json", snapshot, out bool claudeReadError);
        codexSnapshot = ReadSnapshot("codex-usage.json", codexSnapshot, out bool codexReadError);
        var now = DateTimeOffset.UtcNow;
        ClaudeSection.ShowSnapshot(snapshot, now, claudeReadError ? Strings.T("Could not read the update.", "Não foi possível ler a atualização.") : fetchError);
        CodexSection.ShowSnapshot(codexSnapshot, now, codexReadError ? Strings.T("Could not read the update.", "Não foi possível ler a atualização.") : codexError);
        var cf = claudeReadError ? null : snapshot?.FiveHour;
        var cw = claudeReadError ? null : snapshot?.SevenDay;
        var of = codexReadError ? null : codexSnapshot?.FiveHour;
        var ow = codexReadError ? null : codexSnapshot?.SevenDay;
        CombinedSection.ShowCombined(cf, of, cw, ow, now);
        var five = UsageMath.Combined(cf, of, now);
        var week = UsageMath.Combined(cw, ow, now);
        RenderCompactLimit(CompactClaudeFive, cf, now);
        RenderCompactLimit(CompactClaudeWeek, cw, now);
        RenderCompactLimit(CompactCodexFive, of, now);
        RenderCompactLimit(CompactCodexWeek, ow, now);
        CompactCombinedFive.Text = UsageSection.Percent(five);
        CompactCombinedWeek.Text = UsageSection.Percent(week);
        var complete = five != null && week != null;
        Greeting.Text = complete ? Strings.T("Your balance, side by side", "Seu saldo, lado a lado") : Strings.T("Connecting your balances", "Conectando seus saldos");
        var limits = new[] { cf, cw, of, ow }.OfType<Limit>();
        var low = limits.Any(l => UsageMath.IsFresh(l, now) && l.UsedPercentage >= 90);
        StatusDot.Fill = Antenna.Fill = Brush(!complete ? "#D9AF6A" : low ? "#E18472" : "#9AC4AD");
        Freshness.Text = fetching || codexFetching ? Strings.T("Checking subscriptions…", "Consultando assinaturas…") : offline ? Strings.T("Local preview · test data", "Prévia local · dados de teste") : Strings.T("Automatic refresh · every 5 min", "Atualização automática · a cada 5 min");
        Hint.Text = Strings.T("Available percentages · right-click to refresh.", "Percentuais disponíveis · botão direito para atualizar.");
        CompactBase.ToolTip = Strings.T($"Available · 5 hours / week\nClaude: {CompactClaudeFive.Text} / {CompactClaudeWeek.Text}\nCodex: {CompactCodexFive.Text} / {CompactCodexWeek.Text}\nAverage 50/50: {UsageSection.Percent(five)} / {UsageSection.Percent(week)}\nClick to open · drag to move", $"Saldo disponível · 5 horas / semana\nClaude: {CompactClaudeFive.Text} / {CompactClaudeWeek.Text}\nCodex: {CompactCodexFive.Text} / {CompactCodexWeek.Text}\nMédia 50/50: {UsageSection.Percent(five)} / {UsageSection.Percent(week)}\nClique para abrir · arraste para mover");
    }
    private static void RenderCompactLimit(TextBlock text, Limit? limit, DateTimeOffset now)
    {
        text.Text = UsageSection.Percent(UsageMath.Remaining(limit, now));
        var fresh = UsageMath.IsFresh(limit, now);
        text.Opacity = fresh ? 1 : 0.55;
        text.ToolTip = limit == null ? Strings.T("Waiting for a reading", "Aguardando leitura") : $"{(fresh ? Strings.T("Updated", "Atualizado") : Strings.T("Last reading", "Última leitura"))} · {UsageSection.Age(now - limit.ObservedAt)}";
    }
    private void Blink()
    {
        if (!SystemParameters.ClientAreaAnimation) return;
        var animation = new DoubleAnimation(1, 0.15, TimeSpan.FromMilliseconds(100)) { AutoReverse = true };
        ((ScaleTransform)LeftEye.RenderTransform).BeginAnimation(ScaleTransform.ScaleYProperty, animation);
        ((ScaleTransform)RightEye.RenderTransform).BeginAnimation(ScaleTransform.ScaleYProperty, animation);
    }
    private void SetCompact(bool value)
    {
        var right = Left + Width;
        compact = value;
        Width = value ? 200 : 382; Height = value ? 220 : 570;
        Card.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
        CompactBase.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
        Robot.Width = value ? 80 : 72; Robot.Height = value ? 84 : 76;
        Robot.Margin = value ? new Thickness(52, 6, 0, 0) : new Thickness(14, 9, 0, 0);
        Robot.ToolTip = value ? Strings.T("Click to open · drag to move", "Clique para abrir · arraste para mover") : Strings.T("Your usage companion · double-click to collapse", "Seu companheiro de uso · clique duas vezes para recolher");
        Left = right - Width;
        ClampPosition(); SavePosition();
    }
    private void SetPinned(bool value) { Topmost = value; pinMenu.IsChecked = value; PinButton.Foreground = Brush(value ? "#DA9775" : "#8C857B"); PinButton.ToolTip = Strings.T("Always on top: ", "Sempre visível: ") + (value ? Strings.T("on", "ativado") : Strings.T("off", "desativado")); SavePosition(); }
    private void SetWidgetOpacity(double value)
    {
        Opacity = double.IsFinite(value) ? Math.Clamp(value, 0.2, 1) : 1;
        opacityLabel.Text = Strings.T("Opacity", "Opacidade") + $" · {Opacity * 100:0}%";
        if (Math.Abs(opacitySlider.Value - Opacity * 100) > 0.1) opacitySlider.Value = Opacity * 100;
        SavePosition();
    }
    private void TogglePin(object sender, RoutedEventArgs e) => SetPinned(!Topmost);
    private void CollapseWidget(object sender, RoutedEventArgs e) => SetCompact(true);
    private void CloseWidget(object? sender, RoutedEventArgs e) => Close();
    private void OpenUsage(object? sender, RoutedEventArgs e) => Launch("https://claude.ai/settings/usage");
    private static void Launch(string target) { try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); } catch { MessageBox.Show(Strings.T("Could not open this address.", "Não foi possível abrir este endereço."), "QuotaBuddy"); } }
    private void DragHeader(object sender, MouseButtonEventArgs e)
    {
        var source = e.OriginalSource as DependencyObject;
        while (source != null) { if (source is ButtonBase) return; source = VisualTreeHelper.GetParent(source); }
        if (e.ClickCount == 2) { SetCompact(true); return; }
        DragSafely();
    }
    private void DragCompact(object sender, MouseButtonEventArgs e)
    {
        double oldLeft = Left, oldTop = Top;
        DragSafely();
        if (Math.Abs(Left - oldLeft) < 3 && Math.Abs(Top - oldTop) < 3) SetCompact(false);
    }
    private void RobotClick(object sender, MouseButtonEventArgs e) { if (compact) DragCompact(sender, e); else if (e.ClickCount == 2) SetCompact(true); else DragSafely(); e.Handled = true; }
    private void DragSafely() { try { DragMove(); } catch (InvalidOperationException) { } ClampPosition(); SavePosition(); }
    private void ClampPosition()
    {
        var desktop = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        Left = Math.Clamp(Left, desktop.Left, Math.Max(desktop.Left, desktop.Right - Width));
        Top = Math.Clamp(Top, desktop.Top, Math.Max(desktop.Top, desktop.Bottom - Height));
    }
    private void LoadLanguage()
    {
        try {
            var settings = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(Path.Combine(dataDir, "preferences.json")), JsonOptions);
            Strings.Use(settings?.Language);
        } catch { Strings.Use(AppLanguage.English); }
    }

    private void SetLanguage(AppLanguage language)
    {
        if (Strings.Current == language) return;
        Strings.Use(language);
        ApplyLanguage();
        SavePosition();
    }

    private void ApplyLanguage()
    {
        BuildMenu();
        Header.ToolTip = Strings.T("Drag to move • right-click for options", "Arraste para mover • botão direito para opções");
        CollapseButton.ToolTip = Strings.T("Collapse to the canary", "Recolher para o canarinho");
        CloseButton.ToolTip = Strings.T("Close widget", "Fechar widget");
        System.Windows.Automation.AutomationProperties.SetName(PinButton, Strings.T("Toggle always on top", "Alternar sempre visível"));
        System.Windows.Automation.AutomationProperties.SetName(CollapseButton, Strings.T("Collapse", "Recolher"));
        System.Windows.Automation.AutomationProperties.SetName(CloseButton, Strings.T("Close", "Fechar"));
        PinButton.ToolTip = Strings.T("Always on top: ", "Sempre visível: ") + (Topmost ? Strings.T("on", "ativado") : Strings.T("off", "desativado"));
        CompactAvailable.Text = Strings.T("Available", "Disponível");
        CompactWeekLabel.Text = Strings.T("Week", "Semana");
        CompactAverageLabel.Text = Strings.T("Average", "Média");
        Robot.ToolTip = compact ? Strings.T("Click to open · drag to move", "Clique para abrir · arraste para mover") : Strings.T("Your usage companion · double-click to collapse", "Seu companheiro de uso · clique duas vezes para recolher");
        ClaudeSection.ApplyLanguage();
        CodexSection.ApplyLanguage();
        CombinedSection.ApplyLanguage();
        if (IsLoaded) Update();
    }

    private void RestorePosition()
    {
        restoringPreferences = true;
        var area = SystemParameters.WorkArea;
        Left = area.Right - Width - 24; Top = area.Bottom - Height - 24;
        try {
            var settings = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(Path.Combine(dataDir, "preferences.json")), JsonOptions);
            if (settings != null && double.IsFinite(settings.Left) && double.IsFinite(settings.Top)) {
                SetCompact(settings.Compact); Left = settings.Left; Top = settings.Top; SetPinned(settings.Pinned);
                SetWidgetOpacity(settings.WindowOpacity ?? 1);
            }
        } catch { }
        finally { restoringPreferences = false; }
        ClampPosition();
    }
    private void SavePosition()
    {
        if (restoringPreferences) return;
        try { File.WriteAllText(Path.Combine(dataDir, "preferences.json"), JsonSerializer.Serialize(new Preferences(Left, Top, compact, Topmost, Opacity, Strings.Tag), JsonOptions)); } catch { }
    }
}
