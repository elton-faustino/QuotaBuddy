using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace QuotaBuddy;

public sealed class CodexUsageFetcher
{
    private readonly string dataDir;
    public CodexUsageFetcher(string directory) => dataDir = directory;

    public async Task FetchAsync(CancellationToken cancellation = default)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        var ct = deadline.Token;
        var (executable, home) = await Task.Run(FindCodex, ct);
        var start = new ProcessStartInfo(executable) {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            WorkingDirectory = dataDir
        };
        start.ArgumentList.Add("app-server"); start.ArgumentList.Add("--stdio");
        if (!string.IsNullOrWhiteSpace(home)) start.Environment["CODEX_HOME"] = home;
        using var process = new Process { StartInfo = start };
        try {
            if (!process.Start()) throw new FetchException(Strings.T("Could not start the Codex reading.", "Não foi possível iniciar a leitura do Codex."));
            // Drain diagnostics without saving auth-bearing or unrelated output.
            var drain = DrainAsync(process.StandardError, ct);
            await SendAsync(process, new { id = 1, method = "initialize", @params = new { clientInfo = new { name = "quota_buddy", title = "QuotaBuddy", version = "1.3.0" } } }, ct);
            await ResponseAsync(process, 1, ct);
            await SendAsync(process, new { method = "initialized", @params = new { } }, ct);
            await SendAsync(process, new { id = 2, method = "account/rateLimits/read" }, ct);
            var response = await ResponseAsync(process, 2, ct);
            var now = DateTimeOffset.UtcNow;
            var snapshot = Parse(response, now);
            var file = Path.Combine(dataDir, "codex-usage.json");
            var temp = file + "." + Environment.ProcessId + ".tmp";
            await File.WriteAllTextAsync(temp, JsonSerializer.Serialize(snapshot), ct);
            File.Move(temp, file, true);
            process.StandardInput.Close();
        }
        catch (OperationCanceledException) { throw new FetchException(Strings.T("Codex took too long to answer. Keeping the last reading.", "Codex demorou para responder. Mantendo a última leitura.")); }
        catch (System.ComponentModel.Win32Exception) { throw new FetchException(Strings.T("Codex not found. Open the app and try again.", "Codex não encontrado. Abra o aplicativo e tente novamente.")); }
        catch (IOException) { throw new FetchException(Strings.T("The Codex reading was interrupted. Trying again in 5 min.", "Leitura do Codex interrompida. Tentando novamente em 5 min.")); }
        finally {
            try { if (!process.HasExited) { process.Kill(entireProcessTree: true); await process.WaitForExitAsync(); } } catch { }
        }
    }

    private static async Task DrainAsync(StreamReader reader, CancellationToken ct)
    {
        try { var buffer = new char[2048]; while (await reader.ReadAsync(buffer.AsMemory(), ct) > 0) { } } catch { }
    }
    private static async Task SendAsync(Process p, object message, CancellationToken ct)
    {
        await p.StandardInput.WriteLineAsync(JsonSerializer.Serialize(message).AsMemory(), ct);
        await p.StandardInput.FlushAsync(ct);
    }
    private static async Task<JsonElement> ResponseAsync(Process p, int id, CancellationToken ct)
    {
        while (true) {
            var line = await p.StandardOutput.ReadLineAsync(ct);
            if (line == null) throw new FetchException(Strings.T("Codex ended the reading. Open Codex and check your sign-in.", "O Codex encerrou a leitura. Abra o Codex e confira seu login."));
            JsonDocument doc;
            try { doc = JsonDocument.Parse(line); } catch (JsonException) { continue; }
            using (doc) {
                var root = doc.RootElement;
                if (!root.TryGetProperty("id", out var value) || value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var actualId) || actualId != id) continue;
                if (root.TryGetProperty("error", out _)) throw new FetchException(Strings.T("Codex returned no limits. Check the sign-in with your ChatGPT account.", "O Codex não retornou os limites. Confira o login com sua conta ChatGPT."));
                if (root.TryGetProperty("result", out var result)) return result.Clone();
                throw new FetchException(Strings.T("The Codex usage response is incomplete.", "Resposta de uso do Codex incompleta."));
            }
        }
    }

    public static Snapshot Parse(JsonElement root, DateTimeOffset now)
    {
        JsonElement bucket;
        if (root.TryGetProperty("rateLimitsByLimitId", out var map) && map.ValueKind == JsonValueKind.Object) {
            if (!map.TryGetProperty("codex", out bucket)) throw new FetchException(Strings.T("Codex limits are unavailable on this account.", "Limites do Codex indisponíveis nesta conta."));
        } else if (!root.TryGetProperty("rateLimits", out bucket) || bucket.ValueKind != JsonValueKind.Object) {
            throw new FetchException(Strings.T("Codex has not reported usage limits yet.", "O Codex ainda não informou limites de uso."));
        }
        if (bucket.ValueKind != JsonValueKind.Object) throw new FetchException(Strings.T("Codex limits are unavailable on this account.", "Limites do Codex indisponíveis nesta conta."));
        if (bucket.TryGetProperty("limitId", out var bucketId) && bucketId.ValueKind == JsonValueKind.String && bucketId.GetString() != "codex") throw new FetchException(Strings.T("The reading belongs to another limit.", "A leitura recebida pertence a outro limite."));
        Limit? five = null, week = null;
        foreach (var name in new[] { "primary", "secondary" }) {
            if (!bucket.TryGetProperty(name, out var w) || w.ValueKind != JsonValueKind.Object) continue;
            if (!w.TryGetProperty("windowDurationMins", out var d) || d.ValueKind != JsonValueKind.Number || !d.TryGetInt32(out var duration)) continue;
            if (!w.TryGetProperty("usedPercent", out var p) || p.ValueKind != JsonValueKind.Number || !p.TryGetDouble(out var percent) || !double.IsFinite(percent) || percent < 0) continue;
            if (!w.TryGetProperty("resetsAt", out var r) || r.ValueKind != JsonValueKind.Number || !r.TryGetInt64(out var reset) || reset is < 0 or > 253402300799) continue;
            var limit = new Limit(Math.Clamp(percent, 0, 100), reset, now);
            if (duration == 300) five = limit;
            if (duration == 10080) week = limit;
        }
        // Missing windows stay unavailable and replace any earlier cached window.
        if (five == null && week == null) throw new FetchException(Strings.T("Codex reported no 5-hour or weekly window.", "O Codex não informou janelas de 5 horas ou semana."));
        return new Snapshot(1, five, week, now, "codex-app-server");
    }

    private static (string Executable, string? Home) FindCodex()
    {
        string? configured = null, home = null;
        var file = Path.Combine(AppContext.BaseDirectory, "location.json");
        try {
            using var location = JsonDocument.Parse(File.ReadAllText(file));
            if (location.RootElement.TryGetProperty("codexExecutable", out var executable)) configured = executable.GetString();
            if (location.RootElement.TryGetProperty("codexHome", out var h)) home = h.GetString();
        } catch { }
        if (configured != null && File.Exists(configured)) return (configured, home);
        foreach (var directory in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)) {
            try { var candidate = Path.Combine(directory.Trim('"'), "codex.exe"); if (File.Exists(candidate)) return (candidate, home); } catch { }
        }
        var versions = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OpenAI", "Codex", "bin");
        if (Directory.Exists(versions)) {
            var candidate = Directory.GetDirectories(versions).OrderByDescending(Directory.GetLastWriteTimeUtc).Select(d => Path.Combine(d, "codex.exe")).FirstOrDefault(File.Exists);
            if (candidate != null) return (candidate, home);
        }
        var packaged = FindPackagedCodex();
        if (packaged != null) return (packaged, home);
        throw new FetchException(Strings.T("Install or open Codex to connect the ChatGPT balance.", "Instale ou abra o Codex para conectar o saldo do ChatGPT."));
    }

    private static string? packagedCodex;

    private static string? FindPackagedCodex()
    {
        if (packagedCodex != null && File.Exists(packagedCodex)) return packagedCodex;
        packagedCodex = null;
        var start = new ProcessStartInfo("powershell.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
        foreach (var arg in new[] { "-NoProfile", "-NonInteractive", "-Command", "Get-AppxPackage -Name OpenAI.Codex | Sort-Object { [version]$_.Version } -Descending | ForEach-Object { $_.InstallLocation }" }) start.ArgumentList.Add(arg);
        try {
            using var process = Process.Start(start);
            if (process == null) return null;
            var output = process.StandardOutput.ReadToEnd();
            if (!process.WaitForExit(15000)) { try { process.Kill(); } catch { } return null; }
            foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) {
                var candidate = Path.Combine(line, "app", "resources", "codex.exe");
                if (File.Exists(candidate)) return packagedCodex = candidate;
            }
        } catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException) { }
        return null;
    }
}
