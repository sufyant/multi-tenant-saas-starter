namespace Api.IntegrationTests.Observability;

// Section 7, "Telemetry": with an OTLP endpoint, a host sends its logs, metrics and spans over OTLP with the configured header, and no
// email address or token leaves it. The class runs beside the others: a span of another test's host can reach this host's exporter, and
// the filter runs on it too, so no assertion changes. No test checks the sampler (OTEL_TRACES_SAMPLER): in a full run, a listener of
// another host records a span that this host's sampler drops, and the span reaches the exporter, also when the class runs alone.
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
