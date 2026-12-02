using System.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;

namespace Api.IntegrationTests.Fixtures;

// A request that puts personal data into each kind of telemetry that leaves the host (section 7, "Telemetry"): a log value, a span's
// value, its status text and an exception event, as a Wolverine handler records them, and an unhandled exception, which the exception
// handler logs and answers with 500.
internal static partial class TelemetryEndpoints
{
    public const string Path = "/v1/personal-data";

    public const string Address = "ali@northwind.example";

    public const string AcceptLink = "https://app.test/invitations/accept?code=0b8f1c2e-6d4a-4f7b-9e3a-2c5d8e1f4a6b.Xq3mZ8vT1kR7nW2pL9sD4fG6hJ0aB5cE8yU1iO3tQ7w";

    public const string Secret = "Xq3mZ8vT1kR7nW2pL9sD4fG6hJ0aB5cE8yU1iO3tQ7w";

    public static void Map(RouteGroupBuilder v1) => v1.MapPost("/personal-data", Fail);

    private static IResult Fail(ILoggerFactory loggers)
    {
        LogMet(loggers.CreateLogger(typeof(TelemetryEndpoints)), Address, AcceptLink);
        var span = Activity.Current!;
        span.SetTag("test.recipient", Address);
        var exception = new InvalidOperationException($"No invitation for {Address} at {AcceptLink}");
        span.AddException(exception);
        span.SetStatus(ActivityStatusCode.Error, exception.Message);
        throw exception;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The test endpoint met {Email} with {Link}")]
    private static partial void LogMet(ILogger logger, string email, string link);
}
