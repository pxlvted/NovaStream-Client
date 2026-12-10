using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace NovaStream.Desktop;

// Windows MediaPlayer opens a URI without custom headers. This process-local
// adapter forwards only the selected track and its byte-range requests.
internal sealed class AudioStreamHost : IAsyncDisposable
{
    private sealed record StreamTicket(string Path, NovaApi Api, long SongId);
    private volatile StreamTicket? active;
    private readonly SemaphoreSlim starting = new(1);
    private WebApplication? host;
    private Uri? address;

    internal async Task<Uri> OpenAsync(NovaApi api, long songId, CancellationToken token)
    {
        await starting.WaitAsync(token);
        try
        {
            return await OpenCoreAsync(api, songId, token);
        }
        finally
        {
            starting.Release();
        }
    }

    private async Task<Uri> OpenCoreAsync(NovaApi api, long songId, CancellationToken token)
    {
        if (host is null)
        {
            var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { Args = [] });
            builder.Configuration.Sources.Clear();
            builder.Logging.ClearProviders();
            builder.WebHost.ConfigureKestrel(server =>
            {
                server.AddServerHeader = false;
                server.Listen(IPAddress.Loopback, 0);
            });
            var app = builder.Build();
            app.Run(ServeAsync);
            try
            {
                await app.StartAsync(token);
                var endpoints = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>();
                address = new Uri(endpoints!.Addresses.Single());
                host = app;
            }
            catch
            {
                await app.DisposeAsync();
                throw;
            }
        }

        token.ThrowIfCancellationRequested();
        var ticket = new StreamTicket("/" + Convert.ToHexString(RandomNumberGenerator.GetBytes(24)) + ".mp3", api, songId);
        active = ticket;
        return new Uri(address!, ticket.Path);
    }

    internal void CloseTrack() => active = null;

    private async Task ServeAsync(HttpContext context)
    {
        var ticket = active;
        var head = HttpMethods.IsHead(context.Request.Method);
        if (ticket is null || context.Request.Path.Value != ticket.Path || !head && !HttpMethods.IsGet(context.Request.Method))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        try
        {
            using var upstream = await ticket.Api.OpenAudioAsync(ticket.SongId, context.Request.Headers.Range, head, context.RequestAborted);
            context.Response.StatusCode = (int)upstream.StatusCode;
            if (upstream.StatusCode is not (HttpStatusCode.OK or HttpStatusCode.PartialContent or HttpStatusCode.RequestedRangeNotSatisfiable))
                return;

            context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers.AcceptRanges = "bytes";
            context.Response.ContentLength = upstream.Content.Headers.ContentLength;
            if (upstream.Content.Headers.ContentRange is { } range)
                context.Response.Headers.ContentRange = range.ToString();
            context.Response.ContentType = "audio/mpeg";
            if (!head && upstream.IsSuccessStatusCode)
                await upstream.Content.CopyToAsync(context.Response.Body, context.RequestAborted);
        }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException or ObjectDisposedException)
        {
            if (!context.Response.HasStarted)
                context.Response.StatusCode = StatusCodes.Status502BadGateway;
            else
                context.Abort();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await starting.WaitAsync();
        try
        {
            active = null;
            if (host is not null)
                await host.DisposeAsync();
        }
        finally
        {
            starting.Release();
        }
    }
}
