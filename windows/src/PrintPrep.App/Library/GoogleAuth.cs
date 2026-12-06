using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace PrintPrep.App.Library;

/// <summary>
/// Google sign-in for a desktop app: the browser opens Google's sign-in page, Google sends the
/// browser back to a one-off address on this PC (127.0.0.1, a free port) with a code, and the code
/// is swapped for tokens (with PKCE). Only the drive.file scope is asked for: PrintPrep sees the
/// files it made itself, nothing else in the user's Drive.
///
/// The refresh token is kept encrypted for this Windows user (DPAPI) so sign-in is needed once.
/// </summary>
public sealed class GoogleAuth(HttpClient http)
{
    public const string Scope = "https://www.googleapis.com/auth/drive.file";

    private const string AuthEndpoint = "https://accounts.google.com/o/oauth2/v2/auth";
    private const string TokenEndpoint = "https://oauth2.googleapis.com/token";
    private const string RevokeEndpoint = "https://oauth2.googleapis.com/revoke";

    public static readonly string TokenPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PrintPrep", "google.dat");

    private string? refreshToken;
    private string? accessToken;
    private DateTimeOffset expires;
    private readonly SemaphoreSlim gate = new(1, 1);

    /// <summary>
    /// The Google Cloud project's "Desktop app" OAuth client. Put into the exe at build time from the
    /// GOOGLE_DESKTOP_CLIENT_ID / _SECRET repository secrets (see SHARED-LIBRARY.md); the environment
    /// variables of the same name override them when running a local build.
    /// </summary>
    public static string? ClientId => Setting("GOOGLE_DESKTOP_CLIENT_ID", "GoogleClientId");

    /// <summary>Desktop clients have a "secret" that Google says isn't secret; PKCE protects the sign-in.</summary>
    public static string? ClientSecret => Setting("GOOGLE_DESKTOP_CLIENT_SECRET", "GoogleClientSecret");

    public static bool IsConfigured => !string.IsNullOrWhiteSpace(ClientId);

    public bool SignedIn => refreshToken != null;

    private static string? Setting(string env, string metadata)
    {
        var fromEnv = Environment.GetEnvironmentVariable(env);
        if (!string.IsNullOrWhiteSpace(fromEnv)) return fromEnv.Trim();
        var value = Assembly.GetExecutingAssembly().GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == metadata)?.Value;
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    /// <summary>Loads the saved sign-in, if there is one. Returns whether there was.</summary>
    public bool LoadSaved()
    {
        try
        {
            if (!File.Exists(TokenPath)) return false;
            var bytes = ProtectedData.Unprotect(File.ReadAllBytes(TokenPath), Entropy, DataProtectionScope.CurrentUser);
            refreshToken = Encoding.UTF8.GetString(bytes);
            return true;
        }
        catch (Exception)
        {
            refreshToken = null;
            return false;
        }
    }

    /// <summary>Opens the browser for the user to sign in and waits for Google to send them back.</summary>
    public async Task SignInAsync(CancellationToken ct)
    {
        var clientId = ClientId ?? throw new InvalidOperationException("This build has no Google sign-in set up.");
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(32));
        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var state = Base64Url(RandomNumberGenerator.GetBytes(16));

        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var redirect = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/";

        var url = AuthEndpoint +
            $"?client_id={Uri.EscapeDataString(clientId)}" +
            $"&redirect_uri={Uri.EscapeDataString(redirect)}" +
            "&response_type=code" +
            $"&scope={Uri.EscapeDataString(Scope)}" +
            $"&code_challenge={challenge}&code_challenge_method=S256" +
            $"&state={state}" +
            "&access_type=offline&prompt=consent";
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });

        // Wait for the browser to come back (ignoring stray requests such as /favicon.ico).
        while (true)
        {
            using var client = await listener.AcceptTcpClientAsync(ct);
            var query = await ReadRequestQueryAsync(client, ct);
            if (query == null) continue;
            var fields = ParseQuery(query);
            if (fields.GetValueOrDefault("state") != state && !fields.ContainsKey("error"))
            {
                await RespondAsync(client, "This sign-in link is out of date. Go back to PrintPrep and try again.", ct);
                continue;
            }
            if (fields.TryGetValue("error", out var error))
            {
                await RespondAsync(client, "Sign-in was cancelled. You can close this tab.", ct);
                throw new OperationCanceledException($"Google sign-in: {error}");
            }
            if (!fields.TryGetValue("code", out var code)) continue;
            await RespondAsync(client, "Signed in to PrintPrep. You can close this tab and go back to the app.", ct);

            var json = await PostTokenAsync(new Dictionary<string, string>
            {
                ["code"] = code,
                ["client_id"] = clientId,
                ["client_secret"] = ClientSecret ?? "",
                ["redirect_uri"] = redirect,
                ["grant_type"] = "authorization_code",
                ["code_verifier"] = verifier,
            }, ct);
            refreshToken = json["refresh_token"]?.GetValue<string>()
                ?? throw new InvalidOperationException("Google didn't send a refresh token.");
            TakeAccessToken(json);
            Save();
            return;
        }
    }

    /// <summary>A current access token, refreshed when it is about to run out.</summary>
    public async Task<string> AccessTokenAsync(CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try
        {
            if (accessToken != null && DateTimeOffset.UtcNow < expires) return accessToken;
            var refresh = refreshToken ?? throw new InvalidOperationException("Not signed in to Google.");
            JsonNode json;
            try
            {
                json = await PostTokenAsync(new Dictionary<string, string>
                {
                    ["refresh_token"] = refresh,
                    ["client_id"] = ClientId ?? "",
                    ["client_secret"] = ClientSecret ?? "",
                    ["grant_type"] = "refresh_token",
                }, ct);
            }
            catch (GoogleSignInExpiredException)
            {
                Forget();
                throw;
            }
            TakeAccessToken(json);
            return accessToken!;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Signs out on this PC and tells Google to cancel PrintPrep's access for this sign-in.</summary>
    public async Task SignOutAsync()
    {
        var token = refreshToken;
        Forget();
        if (token == null) return;
        try
        {
            using var content = new FormUrlEncodedContent(new Dictionary<string, string> { ["token"] = token });
            using var _ = await http.PostAsync(RevokeEndpoint, content);
        }
        catch (Exception)
        {
            // Offline: the token is gone from this PC anyway.
        }
    }

    private void Forget()
    {
        refreshToken = null;
        accessToken = null;
        try
        {
            File.Delete(TokenPath);
        }
        catch (Exception)
        {
            // Nothing more to do.
        }
    }

    private void TakeAccessToken(JsonNode json)
    {
        accessToken = json["access_token"]!.GetValue<string>();
        var seconds = json["expires_in"]?.GetValue<int>() ?? 3600;
        expires = DateTimeOffset.UtcNow.AddSeconds(Math.Max(60, seconds - 120));
    }

    private void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(TokenPath)!);
        File.WriteAllBytes(TokenPath, ProtectedData.Protect(Encoding.UTF8.GetBytes(refreshToken!), Entropy, DataProtectionScope.CurrentUser));
    }

    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("PrintPrep shared library");

    private async Task<JsonNode> PostTokenAsync(Dictionary<string, string> form, CancellationToken ct)
    {
        using var content = new FormUrlEncodedContent(form);
        using var response = await http.PostAsync(TokenEndpoint, content, ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        JsonNode? json = null;
        try
        {
            json = JsonNode.Parse(text);
        }
        catch (System.Text.Json.JsonException)
        {
        }
        if (response.IsSuccessStatusCode && json != null) return json;
        var error = json?["error"]?.GetValue<string>();
        if (error == "invalid_grant") throw new GoogleSignInExpiredException();
        throw new HttpRequestException($"Google sign-in failed: {json?["error_description"]?.GetValue<string>() ?? error ?? response.ReasonPhrase}");
    }

    private static async Task<string?> ReadRequestQueryAsync(TcpClient client, CancellationToken ct)
    {
        var stream = client.GetStream();
        var buffer = new byte[8192];
        var total = 0;
        while (total < buffer.Length)
        {
            var n = await stream.ReadAsync(buffer.AsMemory(total), ct);
            if (n == 0) break;
            total += n;
            if (Encoding.ASCII.GetString(buffer, 0, total).Contains("\r\n\r\n")) break;
        }
        var firstLine = Encoding.ASCII.GetString(buffer, 0, total).Split("\r\n")[0];
        var parts = firstLine.Split(' ');
        if (parts.Length < 2 || parts[0] != "GET") return null;
        var target = parts[1];
        var q = target.IndexOf('?');
        if (!target.StartsWith("/?", StringComparison.Ordinal) || q < 0)
        {
            await RespondAsync(client, "", ct, notFound: true);
            return null;
        }
        return target[(q + 1)..];
    }

    private static async Task RespondAsync(TcpClient client, string message, CancellationToken ct, bool notFound = false)
    {
        var html = $"<!DOCTYPE html><html><head><meta charset=\"utf-8\"><title>PrintPrep</title></head>" +
            $"<body style=\"font-family:Segoe UI,sans-serif;margin:48px\"><h2>PrintPrep</h2><p>{WebUtility.HtmlEncode(message)}</p></body></html>";
        var body = Encoding.UTF8.GetBytes(html);
        var head = Encoding.ASCII.GetBytes(
            $"HTTP/1.1 {(notFound ? "404 Not Found" : "200 OK")}\r\nContent-Type: text/html; charset=utf-8\r\n" +
            $"Content-Length: {body.Length}\r\nConnection: close\r\n\r\n");
        var stream = client.GetStream();
        await stream.WriteAsync(head, ct);
        await stream.WriteAsync(body, ct);
        await stream.FlushAsync(ct);
    }

    private static Dictionary<string, string> ParseQuery(string query)
    {
        var result = new Dictionary<string, string>();
        foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = pair.IndexOf('=');
            var key = Uri.UnescapeDataString((eq < 0 ? pair : pair[..eq]).Replace('+', ' '));
            var value = eq < 0 ? "" : Uri.UnescapeDataString(pair[(eq + 1)..].Replace('+', ' '));
            result[key] = value;
        }
        return result;
    }

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

/// <summary>The saved sign-in was cancelled (signed out elsewhere, password changed, access removed).</summary>
public sealed class GoogleSignInExpiredException() : Exception("The Google sign-in has expired. Sign in again.");
