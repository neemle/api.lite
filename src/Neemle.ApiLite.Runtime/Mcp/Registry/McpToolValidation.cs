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
        if (tool.OutputSchema is not null)
            Schema(spec.Name, "output schema", tool.OutputSchema, McpSchemaKind.ToolOutput);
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
            return $"has {WithArticle(what)} over {McpRegistryLimits.MaxNameLength} characters";
        return value.Any(char.IsControl) ? $"has {WithArticle(what)} with a control character" : null;
    }

    internal static string WithArticle(string what) => ("aeiou".Contains(what[0]) ? "an " : "a ") + what;

    private static void Arguments(McpToolSpec spec)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var arg in spec.Args)
        {
            Name(spec.Name, arg.Name, "argument name");
            var shown = McpDisplayName.Of(arg.Name);
            if (!seen.Add(arg.Name)) throw Refused(spec.Name, $"declares the argument '{shown}' twice");
            if (arg.Type is null) throw Refused(spec.Name, $"gives the argument '{shown}' no type");
            if (arg.Schema is not null)
                Schema(spec.Name, $"schema of '{shown}'", arg.Schema, McpSchemaKind.ToolArgument);
        }
    }

    // A schema text is at most MaxSchemaBytes of UTF-8 and valid JSON. An argument's text is a fragment of members
    // that tools/list places inside an object, so it is read wrapped in braces: a fragment that closes the object
    // early and opens another is not a document and is refused.
    private static void Schema(string tool, string what, string text, McpSchemaKind kind)
    {
        if (McpSchemaCheck.Flaw(text, kind) is { } flaw) throw Refused(tool, $"has {WithArticle(what)} {flaw}");
    }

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
