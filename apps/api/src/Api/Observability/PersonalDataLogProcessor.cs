using OpenTelemetry;
using OpenTelemetry.Logs;

namespace Api.Observability;

// Runs before the OTLP exporter's processor, so each log leaves the process filtered (section 7, "Telemetry").
internal sealed class PersonalDataLogProcessor : BaseProcessor<LogRecord>
{
    public override void OnEnd(LogRecord data) => PersonalDataFilter.Apply(data);
}
