using System.Collections.Concurrent;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Api.IntegrationTests.Fixtures;

// An OTLP collector of no real backend, for the tests of telemetry (section 7, "Telemetry"). It listens on a port that the system gives,
// answers every export with 200, and keeps each request's body and Authorization header by path: /v1/logs, /v1/metrics, /v1/traces. A
// body is OTLP's protobuf, in which a text is its UTF-8 bytes, so a test looks for a text in the bytes and needs no OTLP parser.
internal sealed class OtlpReceiver : IAsyncDisposable
{
    private readonly ConcurrentQueue<(string Path, string? Authorization, byte[] Body)> _requests = new();
    private readonly WebApplication _app;

    private OtlpReceiver(WebApplication app) => _app = app;

    public string Endpoint { get; private set; } = "";

    public static async Task<OtlpReceiver> StartAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var app = builder.Build();
        var receiver = new OtlpReceiver(app);
        app.MapPost("/v1/{signal}", async (HttpRequest request) =>
        {
            using var body = new MemoryStream();
            await request.Body.CopyToAsync(body, request.HttpContext.RequestAborted);
            receiver._requests.Enqueue((request.Path.Value!, request.Headers.Authorization.ToString(), body.ToArray()));
            return Results.Ok();
        });
        await app.StartAsync(TestContext.Current.CancellationToken);
        receiver.Endpoint = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        return receiver;
    }

    // The settings that make a host export over OTLP to this receiver, with the protocol and the header form that the deployed API uses.
    public IReadOnlyDictionary<string, string?> Settings(string authorization) => new Dictionary<string, string?>
    {
        ["OTEL_EXPORTER_OTLP_ENDPOINT"] = Endpoint,
        ["OTEL_EXPORTER_OTLP_PROTOCOL"] = "http/protobuf",
        ["OTEL_EXPORTER_OTLP_HEADERS"] = $"Authorization={authorization}",
    };

    public IReadOnlyList<byte[]> Bodies(string path) => [.. _requests.Where(request => request.Path == path).Select(request => request.Body)];

    public IReadOnlyList<string?> Authorizations() => [.. _requests.Select(request => request.Authorization).Distinct()];

    // Whether any body of the path holds the bytes.
    public bool Holds(string path, ReadOnlySpan<byte> bytes)
    {
        foreach (var body in Bodies(path))
        {
            if (body.AsSpan().IndexOf(bytes) >= 0)
            {
                return true;
            }
        }

        return false;
    }

    public bool Holds(string path, string text) => Holds(path, System.Text.Encoding.UTF8.GetBytes(text));

    public ValueTask DisposeAsync() => _app.DisposeAsync();
}
