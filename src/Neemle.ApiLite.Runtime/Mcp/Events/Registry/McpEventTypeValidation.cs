using System.Text.Json;

namespace Neemle.ApiLite;

internal static class McpEventTypeValidation
{
    internal static void Check(McpEventType? type, McpEventDelivery enabled)
    {
        if (type is null) throw Refused(null, "is missing");
        Label(type.Name, type.Name, "name");
        Utf8(type.Name, "name", type.Name);
        if (type.Description is null) throw Refused(type.Name, "has no description text");
        Utf8(type.Name, "description", type.Description);
        Delivery(type, enabled);
        Schema(type.Name, "input schema", type.InputSchema);
        Schema(type.Name, "payload schema", type.PayloadSchema);
        Access(type);
    }

    internal static McpRegistryException Refused(string? type, string reason) =>
        new($"MCP event type '{McpDisplayName.Of(type)}' refused: {reason}");

    internal static McpRegistryException Collision(string added, string existing) =>
        new($"MCP event type '{McpDisplayName.Of(added)}' refused: its name equals the registered "
            + $"'{McpDisplayName.Of(existing)}' when names are compared without regard to case");

    private static void Label(string? type, string? value, string what)
    {
        if (McpToolValidation.NameFlaw(value, what) is { } flaw) throw Refused(type, flaw);
    }

    private static void Delivery(McpEventType type, McpEventDelivery enabled)
    {
        if (type.Delivery == 0) throw Refused(type.Name, "declares no delivery mode (Poll, Push or Webhook)");
        if (!McpEventDeliveries.Known(type.Delivery))
            throw Refused(type.Name, "declares a delivery mode that does not exist");
        if ((type.Delivery & ~enabled) != 0)
            throw Refused(type.Name, "declares a delivery mode the host did not enable");
    }

    private static void Schema(string type, string what, string? text)
    {
        if (text is null) throw Refused(type, $"has no {what}");
        if (text.Length > McpRegistryLimits.MaxSchemaBytes) throw TooLarge(type, what);
        var bytes = Utf8(type, what, text);
        if (bytes.Length > McpRegistryLimits.MaxSchemaBytes) throw TooLarge(type, what);
        Shape(type, what, bytes);
    }

    private static McpRegistryException TooLarge(string type, string what) =>
        Refused(type, $"has an {what} over {McpRegistryLimits.MaxSchemaBytes} bytes");

    private static byte[] Utf8(string type, string what, string text) =>
        McpWellFormedText.Utf8(text) ?? throw Refused(type, $"has a {what} that is not well-formed text");

    private static void Shape(string type, string what, byte[] bytes)
    {
        const int levels = McpRegistryLimits.ListedSchemaMaxDepth;
        using var document = Document(bytes);
        if (document?.RootElement.ValueKind != JsonValueKind.Object)
            throw Refused(type, $"has an {what} that is not a JSON object");
        if (!McpEventArguments.FitsDepth(document.RootElement, levels))
            throw Refused(type, $"has an {what} nested over {levels} levels");
    }

    private static JsonDocument? Document(byte[] bytes)
    {
        try
        {
            return JsonDocument.Parse(bytes);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static void Access(McpEventType type)
    {
        if (McpToolValidation.AccessFlaw(type.Security) is { } flaw) throw Refused(type.Name, flaw);
    }
}
