using System.Diagnostics;
using System.Text.RegularExpressions;
using OpenTelemetry.Logs;
using Sentry;

namespace Api.Observability;

// Personal data never leaves the process in an error event (section 7, "Error tracking"), a log or a span (section 7, "Telemetry"). Every
// text of an event, a breadcrumb, a log and a span loses its email addresses and invitation tokens before an SDK sends it. A log names no
// email address, but an exception's message, a URL or a value of a third party may.
internal static partial class PersonalDataFilter
{
    private const string AddressMark = "[email]";

    private const string TokenMark = "[token]";

    // The names of OpenTelemetry's semantic conventions for an exception.
    private const string ExceptionMessage = "exception.message";

    private const string ExceptionStackTrace = "exception.stacktrace";

    public static SentryEvent Apply(SentryEvent sentryEvent)
    {
        if (sentryEvent.Message is { } message)
        {
            message.Message = Replace(message.Message);
            message.Formatted = Replace(message.Formatted);
            message.Params = message.Params?.Select(value => value is string text ? Replace(text) : value).ToList();
        }

        foreach (var exception in sentryEvent.SentryExceptions ?? [])
        {
            exception.Value = Replace(exception.Value);
        }

        var request = sentryEvent.Request;
        request.Url = Replace(request.Url);
        request.QueryString = Replace(request.QueryString);

        // The headers carry the client's address (X-Forwarded-For from the proxy), cookies and tokens; the SDK replaces only the
        // Authorization header.
        request.Headers.Clear();

        foreach (var (key, value) in sentryEvent.Extra.Where(extra => extra.Value is string).ToList())
        {
            sentryEvent.SetExtra(key, Replace((string)value!));
        }

        foreach (var (key, value) in sentryEvent.Tags.ToList())
        {
            sentryEvent.SetTag(key, Replace(value));
        }

        return sentryEvent;
    }

    // A breadcrumb cannot change once it is made, so the filter makes it again.
    public static Breadcrumb Apply(Breadcrumb breadcrumb) => new(
        Replace(breadcrumb.Message) ?? "",
        breadcrumb.Type ?? "default",
        breadcrumb.Data?.ToDictionary(pair => pair.Key, pair => Replace(pair.Value)!),
        breadcrumb.Category,
        breadcrumb.Level);

    // A log that the OTLP exporter sends: its body, its formatted message, its values and its exception. The exporter writes an exception
    // as its type, its message and its stack trace, and an exception's message cannot change, so the filter writes the three as values
    // under the same names and leaves the exception out.
    public static void Apply(LogRecord log)
    {
        log.Body = Replace(log.Body);
        log.FormattedMessage = Replace(log.FormattedMessage);
        var attributes = log.Attributes?.Select(Replace).ToList() ?? [];
        if (log.Exception is { } exception)
        {
            attributes.Add(new("exception.type", exception.GetType().FullName));
            attributes.Add(new(ExceptionMessage, Replace(exception.Message)));
            attributes.Add(new(ExceptionStackTrace, Replace(exception.ToString())));
            log.Exception = null;
        }

        log.Attributes = attributes;
    }

    // A span that the OTLP exporter sends: its values and its status text. An event's values cannot change once the event is added, so the
    // values of an exception's event are filtered when the exception is recorded (Record).
    public static void Apply(Activity span)
    {
        foreach (var (key, value) in span.TagObjects.Where(tag => tag.Value is string).ToList())
        {
            span.SetTag(key, Replace((string)value!));
        }

        if (span.StatusDescription is { } description)
        {
            span.SetStatus(span.Status, Replace(description));
        }
    }

    // The values of an exception's event, before Activity.AddException adds them, as Wolverine calls it for a handler's exception. The
    // values that the caller gives lose their addresses and tokens. AddException adds the exception's own message and stack trace only
    // when the values lack them, so the filter adds them first, filtered.
    public static void Record(Exception exception, ref TagList tags)
    {
        for (var index = 0; index < tags.Count; index++)
        {
            if (tags[index].Value is string text)
            {
                tags[index] = new(tags[index].Key, Replace(text));
            }
        }

        if (!Holds(tags, ExceptionMessage))
        {
            tags.Add(ExceptionMessage, Replace(exception.Message));
        }

        if (!Holds(tags, ExceptionStackTrace))
        {
            tags.Add(ExceptionStackTrace, Replace(exception.ToString()));
        }
    }

    private static bool Holds(TagList tags, string key)
    {
        foreach (var tag in tags)
        {
            if (tag.Key == key)
            {
                return true;
            }
        }

        return false;
    }

    private static KeyValuePair<string, object?> Replace(KeyValuePair<string, object?> attribute) =>
        attribute.Value is string text ? new(attribute.Key, Replace(text)) : attribute;

    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(text))]
    private static string? Replace(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text;
        }

        text = Address().Replace(text, AddressMark);
        text = TokenParameter().Replace(text, TokenMark);
        text = InvitationCode().Replace(text, TokenMark);
        return Jwt().Replace(text, TokenMark);
    }

    // An email address, also with its @ encoded in a URL (%40).
    [GeneratedRegex(@"[A-Z0-9._%+-]+(?:@|%40)[A-Z0-9-]+(?:\.[A-Z0-9-]+)*\.[A-Z]{2,}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Address();

    // The value of a link's parameter that carries a token: the accept link's code (InvitationOptions.AcceptLink), and the identity
    // provider's ticket.
    [GeneratedRegex(@"(?<=[?&](?:code|ticket|__clerk_ticket)=)[^&#\s""']+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TokenParameter();

    // An invitation code on its own, <tenant id>.<secret> (InvitationCode), such as inside a link that is encoded in another link,
    // where it follows "%3D" with no word boundary.
    [GeneratedRegex(@"[0-9A-F]{8}-[0-9A-F]{4}-[0-9A-F]{4}-[0-9A-F]{4}-[0-9A-F]{12}\.[A-Z0-9_-]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex InvitationCode();

    // A JSON Web Token: the identity provider's invitation ticket and a session token.
    [GeneratedRegex(@"\beyJ[A-Z0-9_-]+\.[A-Z0-9_-]+\.[A-Z0-9_-]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Jwt();
}
