using System.Diagnostics;
using Api.Observability;

namespace Api.UnitTests.Observability;

// Section 7, "Telemetry": the exception that a handler records on its span leaves the process without an address or a token. The event
// cannot change once it is added, so the processor filters its values when the exception is recorded.
public sealed class PersonalDataSpanProcessorTests
{
    private const string Address = "ali@northwind.example";

    [Fact]
    public void RecordException_WhileTheProcessorLives_EventHoldsNoAddress()
    {
        using var source = new ActivitySource($"test.{Guid.NewGuid()}");
        using var sampler = new ActivityListener
        {
            ShouldListenTo = candidate => candidate == source,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
        };
        ActivitySource.AddActivityListener(sampler);
        using var processor = new PersonalDataSpanProcessor();
        using var span = source.StartActivity("handler")!;

        span.AddException(new InvalidOperationException($"No account for {Address}"));

        var tags = span.Events.ShouldHaveSingleItem().Tags.ToDictionary();
        tags["exception.type"].ShouldBe(typeof(InvalidOperationException).FullName);
        tags["exception.message"].ShouldBe("No account for [email]");
        tags["exception.stacktrace"].ShouldBe("System.InvalidOperationException: No account for [email]");
    }
}
