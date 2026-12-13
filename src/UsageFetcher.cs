using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace QuotaBuddy;

public sealed class FetchException : Exception
{
    public TimeSpan? RetryIn { get; }
    public bool RateLimited { get; }
    public FetchException(string message, TimeSpan? retryIn = null, bool rateLimited = false) : base(message) { RetryIn = retryIn; RateLimited = rateLimited; }
}

public sealed class UsageFetcher
{
    private const string UsageUrl = "https://api.anthropic.com/api/oauth/usage";
    private const string TokenUrl = "https://platform.claude.com/v1/oauth/token";
    private const string ClientId = "9d1c250a-e61b-44d9-88ed-5944d1962f5e";
    private const string OAuthBeta = "oauth-2025-04-20";
    private static string LoginHint => Strings.T("Run `claude` in a terminal and use /login.", "Rode `claude` no terminal e faça /login.");
    private static readonly string[] DesktopAppMarkers = { @"\AnthropicClaude\", @"\WindowsApps\", @"\AppData\Roaming\Claude\", @"\Packages\Claude_" };
    private static readonly HttpClient Http = CreateClient();
    private readonly string dataDir;
    private readonly string credentialsFile;

    public UsageFetcher(string dataDir)
    {
        this.dataDir = dataDir;
        var configDir = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR") is { Length: > 0 } dir ? dir : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude");
        credentialsFile = Path.Combine(configDir, ".credentials.json");
    }

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("QuotaBuddy/1.3 (Windows)");
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return client;
    }

    public async Task FetchAsync(CancellationToken ct = default)
    {
        var creds = LoadCredentials();
        if (creds.ExpiresAt <= DateTimeOffset.UtcNow.AddMinutes(1)) creds = await RefreshAsync(creds, ct).ConfigureAwait(false);
        var (status, body) = await GetUsageAsync(creds.AccessToken, ct).ConfigureAwait(false);
        if (status == HttpStatusCode.Unauthorized)
        {
            var reread = LoadCredentials();
            creds = reread.AccessToken != creds.AccessToken ? reread : await RefreshAsync(reread, ct).ConfigureAwait(false);
            (status, body) = await GetUsageAsync(creds.AccessToken, ct).ConfigureAwait(false);
        }
        if (status == HttpStatusCode.TooManyRequests) throw new FetchException(Strings.T("Anthropic is rate limiting the request. Keeping the last reading.", "Consulta limitada pela Anthropic. Mantendo a última leitura."), rateLimited: true);
        if (status == HttpStatusCode.Unauthorized) throw new FetchException(Strings.T("Claude Code sign-in refused. ", "Login do Claude Code recusado. ") + LoginHint);
        if (status != HttpStatusCode.OK) throw new FetchException(Strings.T($"Could not read usage (HTTP {(int)status}).", $"Falha ao consultar o uso (HTTP {(int)status})."));
        var now = DateTimeOffset.UtcNow;
        var (five, week) = Parse(body, now);
        await SaveAsync(five, week, now).ConfigureAwait(false);
    }

    private sealed record Credentials(string AccessToken, string RefreshToken, DateTimeOffset ExpiresAt, string[] Scopes);

    private Credentials LoadCredentials()
    {
        if (!File.Exists(credentialsFile)) throw new FetchException(Strings.T("Claude Code sign-in not found. ", "Login do Claude Code não encontrado. ") + LoginHint);
        try
        {
            var oauth = ReadCredentialsRoot()["claudeAiOauth"] as JsonObject ?? throw new FetchException(Strings.T("No Pro/Max sign-in in Claude Code. ", "Nenhum login Pro/Max no Claude Code. ") + LoginHint);
            var access = oauth["accessToken"]?.GetValue<string>();
            var refresh = oauth["refreshToken"]?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(access) || string.IsNullOrWhiteSpace(refresh)) throw new FetchException(Strings.T("Claude Code sign-in is incomplete. ", "Login do Claude Code incompleto. ") + LoginHint);
            var expires = oauth["expiresAt"] is JsonValue e && e.TryGetValue(out long ms) ? DateTimeOffset.FromUnixTimeMilliseconds(ms) : DateTimeOffset.MinValue;
            var scopes = (oauth["scopes"] as JsonArray)?.Select(n => n is JsonValue v && v.TryGetValue(out string? s) ? s : null).OfType<string>().ToArray() ?? Array.Empty<string>();
            return new Credentials(access, refresh, expires, scopes);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            throw new FetchException(Strings.T("Claude Code sign-in file is unreadable.", "Arquivo de login do Claude Code ilegível."));
        }
        catch (IOException)
        {
            throw new FetchException(Strings.T("Could not read the Claude Code sign-in.", "Não foi possível ler o login do Claude Code."), TimeSpan.FromMinutes(1));
        }
    }

    private JsonObject ReadCredentialsRoot()
    {
        using var stream = new FileStream(credentialsFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return JsonNode.Parse(reader.ReadToEnd()) as JsonObject ?? throw new InvalidOperationException();
    }

    private async Task<Credentials> RefreshAsync(Credentials creds, CancellationToken ct)
    {
        if (ClaudeCodeRunning()) throw new FetchException(Strings.T("Claude Code is open: waiting for it to refresh the sign-in.", "Claude Code aberto: aguardando ele renovar o login."), TimeSpan.FromMinutes(1));
        var payload = new Dictionary<string, string> { ["grant_type"] = "refresh_token", ["refresh_token"] = creds.RefreshToken, ["client_id"] = ClientId };
        if (creds.Scopes.Length > 0) payload["scope"] = string.Join(" ", creds.Scopes);
        using var request = new HttpRequestMessage(HttpMethod.Post, TokenUrl) { Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json") };
        HttpStatusCode status;
        string body;
        try
        {
            using var response = await Http.SendAsync(request, ct).ConfigureAwait(false);
            status = response.StatusCode;
            body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            throw new FetchException(Strings.T("No connection to refresh the sign-in. Trying again.", "Sem conexão para renovar o login. Tentando de novo."), TimeSpan.FromMinutes(1));
        }
        if (status == HttpStatusCode.TooManyRequests || (int)status >= 500) throw new FetchException(Strings.T("Sign-in refresh is unavailable right now. Trying again.", "Renovação do login indisponível agora. Tentando de novo."));
        if (status != HttpStatusCode.OK) throw new FetchException(Strings.T("Could not refresh the sign-in. ", "Não foi possível renovar o login. ") + LoginHint);
        string access;
        string refresh;
        long expiresIn;
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            access = root.GetProperty("access_token").GetString() ?? throw new InvalidOperationException();
            refresh = root.TryGetProperty("refresh_token", out var r) && r.ValueKind == JsonValueKind.String ? r.GetString()! : creds.RefreshToken;
            expiresIn = root.TryGetProperty("expires_in", out var e) && e.ValueKind == JsonValueKind.Number ? e.GetInt64() : 3600;
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw new FetchException(Strings.T("Unexpected response while refreshing the sign-in.", "Resposta inesperada ao renovar o login."));
        }
        var expiresAt = DateTimeOffset.UtcNow.AddSeconds(expiresIn);
        SaveCredentials(access, refresh, expiresAt);
        return creds with { AccessToken = access, RefreshToken = refresh, ExpiresAt = expiresAt };
    }

    private void SaveCredentials(string access, string refresh, DateTimeOffset expiresAt)
    {
        var root = ReadCredentialsRoot();
        var oauth = root["claudeAiOauth"] as JsonObject ?? throw new FetchException(Strings.T("The Claude Code sign-in changed during the refresh.", "Login do Claude Code alterado durante a renovação."));
        oauth["accessToken"] = access;
        oauth["refreshToken"] = refresh;
        oauth["expiresAt"] = expiresAt.ToUnixTimeMilliseconds();
        var temp = credentialsFile + ".buddy-" + Environment.ProcessId + ".tmp";
        File.WriteAllText(temp, root.ToJsonString());
        File.Move(temp, credentialsFile, true);
    }

    private static bool ClaudeCodeRunning()
    {
        var processes = Process.GetProcessesByName("claude");
        try
        {
            foreach (var process in processes)
            {
                string? path;
                try { path = process.MainModule?.FileName; } catch { path = null; }
                if (path == null || !DesktopAppMarkers.Any(m => path.Contains(m, StringComparison.OrdinalIgnoreCase))) return true;
            }
            return false;
        }
        finally
        {
            foreach (var process in processes) process.Dispose();
        }
    }

    private static async Task<(HttpStatusCode Status, string Body)> GetUsageAsync(string accessToken, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, UsageUrl);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        request.Headers.Add("anthropic-beta", OAuthBeta);
        try
        {
            using var response = await Http.SendAsync(request, ct).ConfigureAwait(false);
            return (response.StatusCode, await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            throw new FetchException(Strings.T("No connection to Anthropic. Keeping the last reading.", "Sem conexão com a Anthropic. Mantendo a última leitura."), TimeSpan.FromMinutes(1));
        }
    }

    public static (Limit? Five, Limit? Week) Parse(string body, DateTimeOffset now)
    {
        Limit? five = null;
        Limit? week = null;
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.TryGetProperty("limits", out var limits) && limits.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in limits.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object) continue;
                    var kind = Text(item, "kind");
                    if (kind == "session") five ??= Make(Number(item, "percent"), Date(item, "resets_at"), now);
                    else if (kind == "weekly_all") week ??= Make(Number(item, "percent"), Date(item, "resets_at"), now);
                }
            }
            five ??= Legacy(root, "five_hour", now);
            week ??= Legacy(root, "seven_day", now);
        }
        catch (JsonException)
        {
            throw new FetchException(Strings.T("The usage response is unreadable.", "Resposta de uso ilegível."));
        }
        if (five == null && week == null) throw new FetchException(Strings.T("The response carried no usage limits.", "A resposta não trouxe limites de uso."));
        return (five, week);
    }

    private static Limit? Legacy(JsonElement root, string key, DateTimeOffset now) =>
        root.TryGetProperty(key, out var el) && el.ValueKind == JsonValueKind.Object ? Make(Number(el, "utilization"), Date(el, "resets_at"), now) : null;

    private static Limit? Make(double? percent, DateTimeOffset? resetsAt, DateTimeOffset now) =>
        percent is double p && double.IsFinite(p) ? new Limit(Math.Clamp(p, 0, 100), resetsAt?.ToUnixTimeSeconds() ?? 0, now) : null;

    private static string? Text(JsonElement el, string name) => el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static double? Number(JsonElement el, string name) => el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    private static DateTimeOffset? Date(JsonElement el, string name) =>
        Text(el, name) is string s && DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var d) ? d : null;

    private async Task SaveAsync(Limit? five, Limit? week, DateTimeOffset now)
    {
        var file = Path.Combine(dataDir, "usage.json");
        var lockPath = Path.Combine(dataDir, "capture.lock");
        FileStream? lockStream = null;
        for (int attempt = 0; attempt < 25 && lockStream == null; attempt++)
        {
            try { lockStream = new FileStream(lockPath, FileMode.CreateNew, FileAccess.Write, FileShare.None); }
            catch (IOException)
            {
                try { if (DateTime.UtcNow - File.GetLastWriteTimeUtc(lockPath) > TimeSpan.FromSeconds(10)) File.Delete(lockPath); } catch { }
                await Task.Delay(20).ConfigureAwait(false);
            }
        }
        if (lockStream == null) throw new FetchException(Strings.T("The usage file is busy. Trying again.", "Arquivo de uso ocupado. Tentando de novo."), TimeSpan.FromMinutes(1));
        try
        {
            JsonObject root;
            try { root = JsonNode.Parse(File.ReadAllText(file)) as JsonObject ?? new JsonObject(); if (root["schema"]?.GetValue<int>() != 1) root = new JsonObject(); }
            catch { root = new JsonObject(); }
            root["schema"] = 1;
            if (five != null) root["fiveHour"] = ToNode(five);
            if (week != null) root["sevenDay"] = ToNode(week);
            root["lastEventAt"] = now.ToString("O");
            var temp = $"{file}.{Environment.ProcessId}.tmp";
            File.WriteAllText(temp, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, file, true);
        }
        finally
        {
            lockStream.Dispose();
            try { File.Delete(lockPath); } catch { }
        }
    }

    private static JsonObject ToNode(Limit limit) => new()
    {
        ["usedPercentage"] = limit.UsedPercentage,
        ["resetsAt"] = limit.ResetsAt,
        ["observedAt"] = limit.ObservedAt.ToString("O"),
    };
}
