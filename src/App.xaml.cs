using System.IO;
using System.Windows;

namespace QuotaBuddy;
public partial class App : Application
{
    private Mutex? mutex;
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        string? installedData = null;
        var locationFile = Path.Combine(AppContext.BaseDirectory, "location.json");
        if (File.Exists(locationFile)) {
            try { using var location = System.Text.Json.JsonDocument.Parse(File.ReadAllText(locationFile)); installedData = location.RootElement.GetProperty("dataDirectory").GetString(); } catch { }
        }
        var data = Environment.GetEnvironmentVariable("QUOTA_BUDDY_DATA_DIR") ?? installedData ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "QuotaBuddy");
        Directory.CreateDirectory(data);
        var key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(data)))[..16];
        mutex = new Mutex(true, @"Local\QuotaBuddy-" + key, out bool first);
        if (!first) { Shutdown(); return; }
        DispatcherUnhandledException += (_, ev) => {
            File.WriteAllText(Path.Combine(data, "widget-error.log"), ev.Exception.ToString());
            MessageBox.Show(Strings.T("Could not open the widget. Check widget-error.log in the data folder.", "Não foi possível abrir o widget. Consulte widget-error.log na pasta de dados."), "QuotaBuddy");
            ev.Handled = true; Shutdown(1);
        };
        MainWindow = new MainWindow(data);
        MainWindow.Show();
    }
    protected override void OnExit(ExitEventArgs e) { mutex?.Dispose(); base.OnExit(e); }
}
