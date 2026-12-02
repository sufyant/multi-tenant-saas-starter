using System.Diagnostics;
using OpenTelemetry;

namespace Api.Observability;

// Runs before the OTLP exporter's processor, so each span leaves the process filtered (section 7, "Telemetry"). An exception's event
// cannot change once it is added, so the processor also listens to every source and filters the event's values when the exception is
// recorded. The listener samples nothing, so it starts no span of its own.
internal sealed class PersonalDataSpanProcessor : BaseProcessor<Activity>
{
    private readonly ActivityListener _exceptions = new()
    {
        ShouldListenTo = _ => true,
        Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.None,
        ExceptionRecorder = (Activity _, Exception exception, ref TagList tags) => PersonalDataFilter.Record(exception, ref tags),
    };

    public PersonalDataSpanProcessor() => ActivitySource.AddActivityListener(_exceptions);

    public override void OnEnd(Activity data) => PersonalDataFilter.Apply(data);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _exceptions.Dispose();
        }

        base.Dispose(disposing);
    }
}
