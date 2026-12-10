using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;

namespace NovaStream.Desktop;

internal sealed class NovaApi : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private const string SessionName = "novastream.sid";
    private readonly CookieContainer cookies = new();
    private readonly HttpClient client;
    private readonly string sessionPath;

    internal NovaApi(Uri server)
    {
        Server = server;
        var serverId = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(server.AbsoluteUri)));
        sessionPath = Path.Combine(DesktopSettings.DataFolder, "sessions", serverId);
        client = new HttpClient(new HttpClientHandler { CookieContainer = cookies, AllowAutoRedirect = false })
        {
            BaseAddress = server,
            Timeout = TimeSpan.FromSeconds(30)
        };
    }

    internal Uri Server { get; }

    private static readonly Lazy<IDataProtector> SessionProtector = new(() =>
        DataProtectionProvider.Create(new DirectoryInfo(Path.Combine(DesktopSettings.DataFolder, "keys")),
            settings => settings.ProtectKeysWithDpapi()).CreateProtector("NovaStream Desktop listener session"));

    internal bool RestoreSession()
    {
        try
        {
            if (!File.Exists(sessionPath))
                return false;
            var value = SessionProtector.Value.Unprotect(File.ReadAllText(sessionPath));
            cookies.Add(Server, new Cookie(SessionName, value, "/") { HttpOnly = true, Secure = Server.Scheme == "https" });
            return true;
        }
        catch (Exception error) when (error is CryptographicException or IOException or UnauthorizedAccessException or CookieException)
        {
            return false;
        }
    }

    internal void SaveSession()
    {
        var cookie = cookies.GetCookies(Server)[SessionName];
        if (cookie is null)
            return;
        Directory.CreateDirectory(Path.GetDirectoryName(sessionPath)!);
        var temp = sessionPath + "." + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllText(temp, SessionProtector.Value.Protect(cookie.Value));
            File.Move(temp, sessionPath, overwrite: true);
        }
        finally
        {
            File.Delete(temp);
        }
    }

    internal void ForgetSession() => File.Delete(sessionPath);

    internal Task<T> GetAsync<T>(string path, CancellationToken token) => SendAsync<T>(HttpMethod.Get, path, null, token);

    internal async Task<T> SendAsync<T>(HttpMethod method, string path, object? body, CancellationToken token)
    {
        using var response = await SendCoreAsync(method, path, body, token);
        return await response.Content.ReadFromJsonAsync<T>(JsonOptions, token)
            ?? throw new NovaApiException(response.StatusCode, "The server returned an empty response.");
    }

    internal async Task SendAsync(HttpMethod method, string path, object? body, CancellationToken token)
    {
        using var response = await SendCoreAsync(method, path, body, token);
    }

    private async Task<HttpResponseMessage> SendCoreAsync(HttpMethod method, string path, object? body, CancellationToken token)
    {
        using var request = new HttpRequestMessage(method, path)
        {
            Content = body is HttpContent content ? content : body is null ? null : JsonContent.Create(body, options: JsonOptions)
        };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        var response = await client.SendAsync(request, token);
        if (response.IsSuccessStatusCode)
            return response;

        using (response)
        {
            string? message = null;
            try
            {
                var json = await response.Content.ReadFromJsonAsync<JsonElement>(JsonOptions, token);
                if (json.ValueKind == JsonValueKind.Object && json.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.String)
                    message = error.GetString();
            }
            catch (Exception error) when (error is JsonException or NotSupportedException)
            {
            }
            throw new NovaApiException(response.StatusCode, message ?? $"The server returned HTTP {(int)response.StatusCode}.");
        }
    }

    internal async Task<Track> PrepareTrackAsync(Track track, IProgress<string>? progress, CancellationToken token)
    {
        if (track.PlayableId is not null)
            return track;

        progress?.Report("Preparing track on the server…");
        var job = await SendAsync<DownloadJob>(HttpMethod.Post, "/download", track.ServerData(), token);
        while (job.Status == "downloading" && job.DownloadId is { } downloadId)
        {
            progress?.Report($"Preparing track · {Math.Clamp(job.Progress, 0, 100):0}%");
            await Task.Delay(750, token);
            job = await GetAsync<DownloadJob>($"/download/status/{downloadId}", token);
        }

        if (job.Status != "completed" || job.SongId < 1)
            throw new NovaApiException(HttpStatusCode.UnprocessableEntity, job.Message ?? "The server could not prepare this track.");

        return track with
        {
            SongId = job.SongId, Downloaded = true, Status = "completed", SongStatus = "completed",
            CoverUrl = job.Song?.CoverUrl ?? track.CoverUrl, DurationSeconds = job.Song?.DurationSeconds ?? track.DurationSeconds
        };
    }

    internal async Task<HttpResponseMessage> OpenAudioAsync(long songId, string? range, bool head, CancellationToken token)
    {
        using var request = new HttpRequestMessage(head ? HttpMethod.Head : HttpMethod.Get, $"/stream/{songId}");
        if (RangeHeaderValue.TryParse(range, out var header))
            request.Headers.Range = header;
        return await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
    }

    internal async Task<byte[]?> ReadCoverAsync(Uri address, CancellationToken token)
    {
        using var response = await client.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, token);
        return await ReadImageAsync(response, token);
    }

    internal static async Task<byte[]?> ReadImageAsync(HttpResponseMessage response, CancellationToken token)
    {
        const int maxBytes = 6 * 1024 * 1024;
        if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > maxBytes ||
            response.Content.Headers.ContentType?.MediaType?.StartsWith("image/", StringComparison.OrdinalIgnoreCase) != true)
            return null;
        await using var source = await response.Content.ReadAsStreamAsync(token);
        using var buffer = new MemoryStream();
        var block = new byte[32768];
        int count;
        while ((count = await source.ReadAsync(block.AsMemory(), token)) > 0)
        {
            if (buffer.Length + count > maxBytes)
                return null;
            buffer.Write(block, 0, count);
        }
        return buffer.ToArray();
    }

    public void Dispose() => client.Dispose();
}

internal sealed class NovaApiException(HttpStatusCode status, string message) : Exception(message)
{
    internal HttpStatusCode Status { get; } = status;
}
