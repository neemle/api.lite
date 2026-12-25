using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace Neemle.ApiLite;

internal sealed class McpEventRules(McpOptions options)
{
    private const int DataMaxDepth = 64;
    private const int DefaultMaxEvents = 100;
    private const int ShownName = 64;

    private static readonly UTF8Encoding Strict = new(false, true);

    private readonly int payloadMaxBytes = options.EventPayloadMaxBytes;
    private readonly int maxEventsBound = options.EventMaxEventsBound;
    private readonly int maxAgeMsBound = options.EventMaxAgeMsBound;
    private readonly int argumentsMaxBytes = options.EventArgumentsMaxBytes;
    private readonly int argumentsMaxDepth = options.EventArgumentsMaxDepth;

    internal void Name(string name) => Label(name, "name");

    internal string EventId(string id) => Label(id, "eventId");

    internal string Arguments(JsonElement? arguments) =>
        McpEventArguments.Key(arguments, argumentsMaxBytes, argumentsMaxDepth);

    internal JsonElement Data(string name, JsonElement data)
    {
        if (data.ValueKind == JsonValueKind.Undefined) throw Payload(name, "is missing");
        if (JsonMarshal.GetRawUtf8Value(data).Length > payloadMaxBytes)
            throw Payload(name, $"is over {payloadMaxBytes} bytes");
        if (!McpEventArguments.FitsDepth(data, DataMaxDepth))
            throw Payload(name, $"is nested over {DataMaxDepth} levels");
        if (!JsonText.IsWellFormed(data)) throw Payload(name, "is not well-formed text");
        return Copy(data);
    }

    internal int MaxEvents(int? asked)
    {
        if (asked is not { } value) return Math.Min(DefaultMaxEvents, maxEventsBound);
        return value > 0 && value <= maxEventsBound ? value : throw Range("maxEvents", maxEventsBound);
    }

    internal TimeSpan MaxAge(TimeSpan? asked)
    {
        if (asked is not { } value) return TimeSpan.MaxValue;
        return value > TimeSpan.Zero && value <= TimeSpan.FromMilliseconds(maxAgeMsBound)
            ? value
            : throw Range("maxAgeMs", maxAgeMsBound);
    }

    private static JsonElement Copy(JsonElement data)
    {
        var options = new JsonReaderOptions
        {
            CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true, MaxDepth = DataMaxDepth,
        };
        var reader = new Utf8JsonReader(JsonMarshal.GetRawUtf8Value(data), options);
        return JsonElement.ParseValue(ref reader);
    }

    private static string Label(string value, string member) =>
        McpToolValidation.NameFlaw(value, member) is null && IsWellFormed(value)
            ? value
            : throw McpEventRefusedException.Invalid(member);

    private static bool IsWellFormed(string text)
    {
        try
        {
            Strict.GetByteCount(text);
            return true;
        }
        catch (EncoderFallbackException)
        {
            return false;
        }
    }

    private static McpEventRefusedException Range(string member, int bound) =>
        new(member, $"Invalid params: {member} is between 1 and {bound}");

    private static McpEventRefusedException Payload(string name, string reason)
    {
        var shown = string.Concat(name.EnumerateRunes().Take(ShownName));
        return new("data", $"Invalid params: data of event type '{shown}' {reason}");
    }
}
