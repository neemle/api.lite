using Xunit;
using static Neemle.ApiLite.Tests.McpRegistryFixtures;

namespace Neemle.ApiLite.Tests;

// UC-047 S6, fail closed: every row below is refused naming the tool, and a refusal publishes nothing.
public class McpRegistryRefusalTests
{
    private const string Name = "runtime.row";

    private const int Limit = McpRegistryLimits.MaxSchemaBytes;

    // Closes the object that tools/list opens for the argument and opens a second member list of its own.
    private const string Escaping = "\"x\":1},\"y\":{\"z\":2";

    public static TheoryData<string> Rows => new()
    {
        "no security", "unset access", "undefined access kind", "permission without a name",
        "permission blank", "permission control", "permission too long", "public with a permission name",
        "no handler", "no description", "no arguments", "argument without a name", "argument twice",
        "argument without a type", "argument schema not json", "argument schema escapes the object",
        "argument schema too large", "argument schema multibyte too large",
        "output schema not json", "output schema empty", "output schema lone surrogate",
        "output schema too large", "output schema multibyte too large", "output schema truncated",
    };

    [Theory(DisplayName = "a registration that does not declare its access, or that carries an invalid part, is "
                          + "refused naming the tool and nothing is published")]
    [MemberData(nameof(Rows))]
    public void Each_refusal_row_publishes_nothing(string row)
    {
        var registry = Registry();
        var before = registry.Snapshot();

        var refusal = Refusal(() => registry.Add(Row(row)));

        Assert.Contains(Name, refusal.Message, StringComparison.Ordinal);
        Assert.Same(before, registry.Snapshot());
        Assert.Equal(0, registry.Version);
    }

    [Fact(DisplayName = "an empty, blank, too long or control-character tool name is refused and nothing is published")]
    public void A_bad_tool_name_is_refused()
    {
        var registry = Registry();
        var names = new[] { "", "  ", new string('n', 129), "bad\u0001name", "bad\u007fname", "bad\u0085name" };
        foreach (var name in names) Refusal(() => registry.Add(Tool(name)));

        Assert.Equal(0, registry.Version);
        Assert.True(registry.Snapshot().IsEmpty);
        Assert.Throws<McpRegistryException>(() => registry.Add(new McpRuntimeTool(default, null, Open(), Handler)));
    }

    [Fact(DisplayName = "a refusal never echoes a control character of a hostile name, and shortens a long one")]
    public void A_refusal_message_is_printable()
    {
        var refusal = Refusal(() => Registry().Add(Tool("line\nbreak" + new string('x', 100) + "\u0001")));

        Assert.DoesNotContain('\n', refusal.Message);
        Assert.DoesNotContain('\u0001', refusal.Message);
        Assert.Contains("line?break", refusal.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(new string('x', 100), refusal.Message, StringComparison.Ordinal);
        Assert.Contains("(no name)", Refusal(() => Registry().Add(Tool(""))).Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the limits are accepted exactly: a 128-character name, a 128-character permission and "
                        + "schemas of MaxSchemaBytes bytes")]
    public void The_limits_themselves_are_accepted()
    {
        var registry = Registry();
        var longest = new string('n', McpRegistryLimits.MaxNameLength);
        var exact = new McpToolArgumentSpec("a", "string", false, null, Schema: Fragment(Limit));
        var secured = new McpToolSecurity(McpToolAccess.Permission(longest));
        var output = Json(Limit);

        registry.Add(new McpRuntimeTool(Spec(longest, "d", exact), output, secured, Handler));

        Assert.Equal(1, registry.Version);
        Assert.Equal(McpRegistryLimits.MaxSchemaBytes, registry.Snapshot().Added[longest].OutputSchema!.Length);
        Assert.Equal(McpRegistryLimits.MaxSchemaBytes, exact.Schema!.Length);
    }

    [Fact(DisplayName = "an argument schema fragment that is empty is no schema (tools/list publishes the type "
                        + "instead) and is accepted")]
    public void An_empty_argument_fragment_is_no_schema()
    {
        var registry = Registry();
        var empty = new McpToolArgumentSpec("a", "string", false, null, Schema: "");

        registry.Add(Tool("runtime.one") with { Spec = Spec("runtime.one", "d", empty) });

        Assert.Equal(1, registry.Version);
    }

    [Fact(DisplayName = "a schema whose characters fit but whose UTF-8 bytes do not is refused, one that fits in bytes "
                        + "is accepted")]
    public void The_size_bound_counts_bytes_not_characters()
    {
        var registry = Registry();
        var fits = "{\"d\":\"" + new string('\u00e9', (McpRegistryLimits.MaxSchemaBytes - 8) / 2) + "\"}";

        registry.Add(new McpRuntimeTool(Spec("fits", "d"), fits, Open(), Handler));

        Assert.Equal(1, registry.Version);
        Assert.True(System.Text.Encoding.UTF8.GetByteCount(fits) <= McpRegistryLimits.MaxSchemaBytes);
    }

    [Fact(DisplayName = "Replace of a runtime tool applies the same rules: no access, no handler and a bad schema "
                        + "are refused and the old entry stays")]
    public void Replace_of_a_runtime_tool_is_checked_like_an_add()
    {
        var registry = Registry();
        registry.Add(Tool("runtime.one", "kept"));
        var noAccess = new McpRuntimeTool(Spec("runtime.one", "x"), null, null, Handler);
        var noHandler = new McpRuntimeTool(Spec("runtime.one", "x"), null, Open(), null);
        var badSchema = new McpRuntimeTool(Spec("runtime.one", "x"), "nope", Open(), Handler);

        foreach (var entry in new[] { noAccess, noHandler, badSchema }) Refusal(() => registry.Replace(entry));

        Assert.Equal("kept", registry.Snapshot().Added["runtime.one"].Spec.Description);
        Assert.Equal(1, registry.Version);
    }

    [Fact(DisplayName = "a spec that replaces a generated tool carries no access and no handler, and a bad schema in "
                        + "it is refused")]
    public void A_replacement_of_a_generated_tool_is_checked()
    {
        var registry = Registry();
        var withAccess = new McpRuntimeTool(Spec("base.alpha", "x"), null, Open(), null);
        var withHandler = new McpRuntimeTool(Spec("base.alpha", "x"), null, null, Handler);
        var badSchema = Replacement("base.alpha", "x", "not json");

        foreach (var entry in new[] { withAccess, withHandler, badSchema }) Refusal(() => registry.Replace(entry));

        Assert.Equal(0, registry.Version);
        Assert.True(registry.Snapshot().IsEmpty);
    }

    private static Task<string> Handler(McpToolInvocation call) => Task.FromResult("{}");

    // A document of exactly this many UTF-8 bytes: {"d":"xxxx"} is 8 bytes of frame and the rest of x.
    private static string Json(int bytes) => "{\"d\":\"" + new string('x', bytes - 8) + "\"}";

    // A schema fragment (members, no braces) of exactly this many bytes: "d":"xxxx" is 6 bytes of frame.
    private static string Fragment(int bytes) => "\"d\":\"" + new string('x', bytes - 6) + "\"";

    private static McpRuntimeTool Row(string row)
    {
        var tool = Tool(Name);
        return row switch
        {
            "no security" => tool with { Security = null },
            "unset access" => tool with { Security = new McpToolSecurity(default) },
            "undefined access kind" => Secured(tool, new McpToolAccess((McpAccessKind)99)),
            "permission without a name" => Secured(tool, McpToolAccess.Permission(null!)),
            "permission blank" => Secured(tool, McpToolAccess.Permission("   ")),
            "permission control" => Secured(tool, McpToolAccess.Permission("read\u0000all")),
            "permission too long" => Secured(tool, McpToolAccess.Permission(new string('p', 129))),
            "public with a permission name" => Secured(tool, new McpToolAccess(McpAccessKind.Public, "read")),
            "no handler" => tool with { Handler = null },
            _ => SpecRow(tool, row),
        };
    }

    private static McpRuntimeTool SpecRow(McpRuntimeTool tool, string row) => row switch
    {
        "no description" => tool with { Spec = new McpToolSpec(Name, null!, []) },
        "no arguments" => tool with { Spec = new McpToolSpec(Name, "d", null!) },
        "argument without a name" => WithArgument(tool, Argument("", null)),
        "argument twice" => tool with { Spec = Spec(Name, "d", Argument("a", null), Argument("a", null)) },
        "argument without a type" => WithArgument(tool, new McpToolArgumentSpec("a", null!, false, null)),
        "argument schema not json" => WithArgument(tool, Argument("a", "not json")),
        "argument schema escapes the object" => WithArgument(tool, Argument("a", Escaping)),
        "argument schema too large" => WithArgument(tool, Argument("a", Fragment(Limit + 1))),
        "argument schema multibyte too large" => WithArgument(tool, Argument("a", WideFragment())),
        _ => OutputRow(tool, row),
    };

    private static McpRuntimeTool OutputRow(McpRuntimeTool tool, string row) => row switch
    {
        "output schema not json" => tool with { OutputSchema = "{\"a\":" },
        "output schema empty" => tool with { OutputSchema = "" },
        "output schema lone surrogate" => tool with { OutputSchema = "{\"a\":\"\ud800\"}" },
        "output schema too large" => tool with { OutputSchema = Json(Limit + 1) },
        "output schema multibyte too large" => tool with { OutputSchema = Wide() },
        "output schema truncated" => tool with { OutputSchema = "[1,2" },
        _ => throw new ArgumentOutOfRangeException(nameof(row), row, "no such row"),
    };

    private static McpToolArgumentSpec Argument(string name, string? schema) =>
        new(name, "string", false, null, Schema: schema);

    private static McpRuntimeTool WithArgument(McpRuntimeTool tool, McpToolArgumentSpec argument) =>
        tool with { Spec = Spec(Name, "d", argument) };

    private static McpRuntimeTool Secured(McpRuntimeTool tool, McpToolAccess access) =>
        tool with { Security = new McpToolSecurity(access) };

    // Fewer characters than MaxSchemaBytes, more bytes than it: valid JSON text of two-byte characters.
    private static string Wide() => "{\"d\":\"" + new string('\u00e9', Limit / 2) + "\"}";

    private static string WideFragment() => "\"d\":\"" + new string('\u00e9', Limit / 2) + "\"";
}
