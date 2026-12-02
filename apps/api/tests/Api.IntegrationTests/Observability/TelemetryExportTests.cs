using System.Diagnostics;

namespace Api.IntegrationTests.Observability;

// Section 7, "Telemetry": with an OTLP endpoint, a host sends its logs, metrics and spans over OTLP with the configured header, and no
// email address or token leaves it. The SDK's own variables choose the sampler. Every host in the process starts spans from the same
// sources, and a span that another host's listener records reaches this host's exporter whatever its sampler decides: the class runs
// alone.
[Collection(typeof(RunsAlone))]
public sealed class TelemetryExportTests
{
    private const string Authorization = "Bearer test-source-token";

    [Fact]
    public async Task Export_Request_SendsALogAMetricAndASpanWithTheHeader()
    {
        await using var receiver = await OtlpReceiver.StartAsync();

        await SendAsync(receiver.Settings(Authorization), client => client.PostAsync(TelemetryEndpoints.Path, null, TestContext.Current.CancellationToken));

        receiver.Holds("/v1/logs", "The test endpoint met").ShouldBeTrue();
        receiver.Holds("/v1/metrics", "http.server.request.duration").ShouldBeTrue();
        receiver.Holds("/v1/traces", TelemetryEndpoints.Path).ShouldBeTrue();
        receiver.Authorizations().ShouldBe([Authorization]);
    }

    [Theory]
    [InlineData("/v1/logs")]
    [InlineData("/v1/metrics")]
    [InlineData("/v1/traces")]
    public async Task Export_RequestWithPersonalData_SendsNoAddressAndNoToken(string signal)
    {
        await using var receiver = await OtlpReceiver.StartAsync();

        await SendAsync(receiver.Settings(Authorization), client => client.PostAsync(TelemetryEndpoints.Path, null, TestContext.Current.CancellationToken));

        receiver.Bodies(signal).ShouldNotBeEmpty();
        receiver.Holds(signal, TelemetryEndpoints.Address).ShouldBeFalse();
        receiver.Holds(signal, TelemetryEndpoints.Secret).ShouldBeFalse();
    }

    // The filter replaces the values, so the logs and the spans still tell what happened.
    [Theory]
    [InlineData("/v1/logs")]
    [InlineData("/v1/traces")]
    public async Task Export_RequestWithPersonalData_SendsTheMarks(string signal)
    {
        await using var receiver = await OtlpReceiver.StartAsync();

        await SendAsync(receiver.Settings(Authorization), client => client.PostAsync(TelemetryEndpoints.Path, null, TestContext.Current.CancellationToken));

        receiver.Holds(signal, "No invitation for [email] at https://app.test/invitations/accept?code=[token]").ShouldBeTrue();
    }

    // The deployed sampler: a request whose caller sampled its trace keeps its spans, and a request that starts a trace keeps them at the
    // ratio, here 0.
    [Fact]
    public async Task Export_ParentBasedRatioZero_SendsOnlyTheSpansOfASampledParent()
    {
        await using var receiver = await OtlpReceiver.StartAsync();
        var settings = new Dictionary<string, string?>(receiver.Settings(Authorization))
        {
            ["OTEL_TRACES_SAMPLER"] = "parentbased_traceidratio",
            ["OTEL_TRACES_SAMPLER_ARG"] = "0",
        };
        var traceId = ActivityTraceId.CreateRandom();

        await SendAsync(settings, async client =>
        {
            await client.PostAsync("/v1/throws", null, TestContext.Current.CancellationToken);
            using var request = new HttpRequestMessage(HttpMethod.Get, "/v1/ping");
            request.Headers.Add("traceparent", $"00-{traceId}-{ActivitySpanId.CreateRandom()}-01");
            return await client.SendAsync(request, TestContext.Current.CancellationToken);
        });

        receiver.Holds("/v1/traces", BytesOf(traceId)).ShouldBeTrue();
        receiver.Holds("/v1/traces", "/v1/throws").ShouldBeFalse();
    }

    private static byte[] BytesOf(ActivityTraceId traceId)
    {
        var bytes = new byte[16];
        traceId.CopyTo(bytes);
        return bytes;
    }

    // Starts a host that exports to the receiver, sends the requests, and stops the host, which flushes every export.
    private static async Task SendAsync(IReadOnlyDictionary<string, string?> settings, Func<HttpClient, Task<HttpResponseMessage>> send)
    {
        var host = await PipelineHost.StartAsync(settings);
        await using (host)
        {
            await send(host.CreateClient());
        }
    }
}
