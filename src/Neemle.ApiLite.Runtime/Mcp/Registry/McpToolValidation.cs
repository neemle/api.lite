using System.Text.Json;

namespace Neemle.ApiLite;

// Registration validation, fail closed: every check throws McpRegistryException naming the tool, before anything is
// published. A runtime entry that would break tools/list for every client (a null part, a schema that is not JSON)
// is refused here rather than found when the list is rendered.
internal static class McpToolValidation
{
    // The parts of an entry ADDED at run time (or replacing a runtime entry) beyond its published surface: the access
    // it declares and its handler. There is no open default.
    internal static void RuntimeParts(string name, McpRuntimeTool tool)
    {
        Access(name, tool.Security);
        if (tool.Handler is null) throw Refused(name, "has no handler");
    }

    // A spec replacing a generated tool: its gates and its handler stay the host's, so it may carry neither.
    internal static void BaseParts(string name, McpRuntimeTool tool)
    {
        if (tool.Security is not null || tool.Handler is not null)
            throw Refused(name, "replaces a generated tool and may carry no access or handler: they stay the host's");
    }

    // The name of the entry, after checking what tools/list publishes of it: the name, the description, the
    // arguments and the schema texts.
    internal static string Surface(McpRuntimeTool? tool)
    {
        if (tool is null) throw Refused(null, "is missing");
        var spec = tool.Spec;
        Name(spec.Name, spec.Name, "name");
        if (spec.Description is null) throw Refused(spec.Name, "has no description text");
        if (spec.Args is null) throw Refused(spec.Name, "has no argument list");
        Arguments(spec);
        if (tool.OutputSchema is not null) Schema(spec.Name, "output schema", tool.OutputSchema, false);
        return spec.Name;
    }

    internal static McpRegistryException Refused(string? tool, string reason) =>
        new($"MCP tool '{McpDisplayName.Of(tool)}' refused: {reason}");

    // A name is not empty, at most MaxNameLength characters and holds no control character. The tool is the subject
    // of the refusal: for the tool's own name it is the same text.
    private static void Name(string? tool, string? value, string what)
    {
        if (NameFlaw(value, what) is { } flaw) throw Refused(tool, flaw);
    }

    internal static string? NameFlaw(string? value, string what)
    {
        if (string.IsNullOrWhiteSpace(value)) return $"has an empty {what}";
        if (value.Length > McpRegistryLimits.MaxNameLength)
            return $"has a {what} over {McpRegistryLimits.MaxNameLength} characters";
        return value.Any(char.IsControl) ? $"has a {what} with a control character" : null;
    }

    private static void Arguments(McpToolSpec spec)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var arg in spec.Args)
        {
            Name(spec.Name, arg.Name, "argument name");
            var shown = McpDisplayName.Of(arg.Name);
            if (!seen.Add(arg.Name)) throw Refused(spec.Name, $"declares the argument '{shown}' twice");
            if (arg.Type is null) throw Refused(spec.Name, $"gives the argument '{shown}' no type");
            if (arg.Schema is not null) Schema(spec.Name, $"schema of '{shown}'", arg.Schema, true);
        }
    }

    // A schema text is at most MaxSchemaBytes of UTF-8 and valid JSON. An argument's text is a fragment of members
    // that tools/list places inside an object, so it is read wrapped in braces: a fragment that closes the object
    // early and opens another is not a document and is refused.
    private static void Schema(string tool, string what, string text, bool fragment)
    {
        if (text.Length > McpRegistryLimits.MaxSchemaBytes) throw TooLarge(tool, what);
        var bytes = Utf8(tool, what, fragment ? "{" + text + "}" : text);
        if (bytes.Length - (fragment ? 2 : 0) > McpRegistryLimits.MaxSchemaBytes) throw TooLarge(tool, what);
        Depth(tool, what, bytes, fragment);
    }

    private static void Depth(string tool, string what, byte[] bytes, bool fragment)
    {
        var levels = fragment ? McpRegistryLimits.ArgumentSchemaMaxDepth : McpRegistryLimits.ListedSchemaMaxDepth;
        using var document = Document(tool, what, bytes);
        if (!McpEventArguments.FitsDepth(document.RootElement, levels))
            throw Refused(tool, $"has a {what} nested over {levels} levels");
    }

    private static JsonDocument Document(string tool, string what, byte[] bytes)
    {
        try
        {
            return JsonDocument.Parse(bytes);
        }
        catch (JsonException)
        {
            throw Refused(tool, $"has a {what} that is not valid JSON");
        }
    }

    // Strict: text with a lone surrogate has no UTF-8 form, and tools/list would publish a replacement character.
    private static byte[] Utf8(string tool, string what, string text) =>
        McpWellFormedText.Utf8(text) ?? throw Refused(tool, $"has a {what} that is not valid JSON text");

    private static McpRegistryException TooLarge(string tool, string what) =>
        Refused(tool, $"has a {what} over {McpRegistryLimits.MaxSchemaBytes} bytes");

    private static void Access(string name, McpToolSecurity? security)
    {
        if (AccessFlaw(security) is { } flaw) throw Refused(name, flaw);
    }

    internal static string? AccessFlaw(McpToolSecurity? security)
    {
        const string none = "declares no access (Public, Authenticated or a Permission)";
        if (security is null) return none;
        var access = security.Access;
        return access.Kind switch
        {
            McpAccessKind.Public or McpAccessKind.Authenticated => access.PermissionName is null
                ? null
                : "names a permission for an access that takes none",
            McpAccessKind.Permission => NameFlaw(access.PermissionName, "permission name"),
            _ => none,
        };
    }
}
