using System.Net.Http;
using System.Text.Json;

namespace NovaStream.Desktop;

internal static class ServerConnection
{
    private static readonly HttpClient Client = new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false
    })
    {
        Timeout = TimeSpan.FromSeconds(10),
        MaxResponseContentBufferSize = 16 * 1024
    };

    internal static bool TryParse(string input, out Uri? server)
    {
        var value = input.Trim();
        server = null;
        if (!value.Contains("://", StringComparison.Ordinal))
            value = "https://" + value;

        if (!Uri.TryCreate(value, UriKind.Absolute, out var url) ||
            url.Scheme is not ("http" or "https") || url.Host.Length == 0 ||
            url.UserInfo.Length > 0 || url.AbsolutePath != "/" ||
            url.Query.Length > 0 || url.Fragment.Length > 0)
            return false;

        server = new Uri(url.GetLeftPart(UriPartial.Authority) + "/");
        return true;
    }

    internal static bool IsSameOrigin(Uri server, string address) =>
        Uri.TryCreate(address, UriKind.Absolute, out var page) &&
        page.Scheme == server.Scheme && page.IdnHost == server.IdnHost && page.Port == server.Port &&
        page.UserInfo.Length == 0;

    internal static async Task VerifyAsync(Uri server, CancellationToken cancellationToken)
    {
        using var response = await Client.GetAsync(new Uri(server, "health"), cancellationToken);
        if ((int)response.StatusCode is >= 300 and < 400)
            throw new InvalidOperationException("The server redirected the connection. Enter its final address, including https:// if required.");

        if (!response.IsSuccessStatusCode || response.Content.Headers.ContentType?.MediaType != "application/json")
            throw new InvalidOperationException($"NovaStream’s /health endpoint was unavailable (HTTP {(int)response.StatusCode}). Check the server address.");

        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        if (json.RootElement.ValueKind != JsonValueKind.Object ||
            !json.RootElement.TryGetProperty("status", out var status) ||
            status.ValueKind != JsonValueKind.String || status.GetString() != "ok")
            throw new InvalidOperationException("This address did not return a valid NovaStream health response.");
    }
}
