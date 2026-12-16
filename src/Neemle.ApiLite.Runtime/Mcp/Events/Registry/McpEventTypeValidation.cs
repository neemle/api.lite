using System.Text;
using System.Text.Json;

namespace Neemle.ApiLite;

internal static class McpEventTypeValidation
{
    private const string NoAccess = "declares no access (Public, Authenticated or a Permission)";

    private static readonly UTF8Encoding Strict = new(false, true);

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
        new($"MCP event type '{Display(type)}' refused: {reason}");

    internal static McpRegistryException Collision(string added, string existing) =>
        new($"MCP event type '{Display(added)}' refused: its name equals the registered '{Display(existing)}' "
            + "when names are compared without regard to case");

    private static void Label(string? type, string? value, string what)
    {
        if (string.IsNullOrWhiteSpace(value)) throw Refused(type, $"has an empty {what}");
        if (value.Length > McpRegistryLimits.MaxNameLength)
            throw Refused(type, $"has a {what} over {McpRegistryLimits.MaxNameLength} characters");
        if (value.Any(char.IsControl)) throw Refused(type, $"has a {what} with a control character");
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
        if (!IsObject(bytes)) throw Refused(type, $"has an {what} that is not a JSON object");
    }

    private static McpRegistryException TooLarge(string type, string what) =>
        Refused(type, $"has an {what} over {McpRegistryLimits.MaxSchemaBytes} bytes");

    private static byte[] Utf8(string type, string what, string text)
    {
        try
        {
            return Strict.GetBytes(text);
        }
        catch (EncoderFallbackException)
        {
            throw Refused(type, $"has a {what} that is not well-formed text");
        }
    }

    private static bool IsObject(byte[] bytes)
    {
        try
        {
            using var document = JsonDocument.Parse(bytes);
            return document.RootElement.ValueKind == JsonValueKind.Object;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static void Access(McpEventType type)
    {
        if (type.Security?.Access is not { } access) throw Refused(type.Name, NoAccess);
        switch (access.Kind)
        {
            case McpAccessKind.Public:
            case McpAccessKind.Authenticated:
                if (access.PermissionName is not null)
                    throw Refused(type.Name, "names a permission for an access that takes none");
                break;
            case McpAccessKind.Permission:
                Label(type.Name, access.PermissionName, "permission name");
                break;
            default:
                throw Refused(type.Name, NoAccess);
        }
    }

    private static string Display(string? name) => string.IsNullOrEmpty(name)
        ? "(no name)"
        : string.Concat(name.Take(64).Select(c => char.IsControl(c) ? '?' : c));
}
