namespace Api.IntegrationTests.Observability;

// Section 7, "Telemetry": with an OTLP endpoint, a host sends its logs, metrics and spans over OTLP with the configured header, and no
// email address or token leaves it. Every host in the process starts spans from the same sources, so another test's spans would reach
// this host's exporter: the class runs alone. No test checks the sampler (OTEL_TRACES_SAMPLER): after the tests of error tracking, the
// heartbeat or the trace id had run in the process, a request that started its trace reached the exporter with a ratio of 0.
[Collection(nameof(RunsAlone))]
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
