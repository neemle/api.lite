namespace Neemle.ApiLite.Tests;

internal sealed class VisibilityHost(
    IReadOnlyList<McpToolSpec> tools, IReadOnlyDictionary<string, McpGeneratedToolAccess> rows) : McpHost
{
    internal const string Open = "vis.open";

    internal const string Signed = "vis.signed";

    internal const string Guarded = "vis.guarded";

    internal const string Bound = "vis.bound";

    internal const string Bare = "vis.bare";

    internal const string Needed = "items.write";

    internal const string Anonymous = "";

    internal const string Plain = "11111111-1111-1111-1111-111111111111";

    internal const string Granted = "22222222-2222-2222-2222-222222222222";

    internal const string NotAGuid = "not-a-guid";

    internal static readonly McpGeneratedToolAccess Public = new(false, null, false);

    internal static readonly McpGeneratedToolAccess Authenticated = new(true, null, false);

    internal static readonly McpGeneratedToolAccess Permission = new(true, Needed, false);

    protected override IReadOnlyList<McpToolSpec> Catalogue => tools;

    protected override IReadOnlyDictionary<string, McpGeneratedToolAccess> ToolAccess => rows;

    protected override IReadOnlyDictionary<string, string> OutputSchemas { get; } =
        tools.ToDictionary(tool => tool.Name, tool => $$"""{"type":"object","title":"schema-of-{{tool.Name}}"}""");

    internal static McpToolSpec Spec(string name) => new(name, "tool " + name, []);

    internal static McpToolSpec[] Specs(params string[] names) => [.. names.Select(Spec)];

    internal static Dictionary<string, McpGeneratedToolAccess> Rows(
        params (string Tool, McpGeneratedToolAccess Row)[] rows) =>
        rows.ToDictionary(row => row.Tool, row => row.Row, StringComparer.Ordinal);

    internal static VisibilityHost Standard() => new(
        Specs(Open, Signed, Guarded),
        Rows((Open, Public), (Signed, Authenticated), (Guarded, Permission)));

    internal static ApiLiteMcpHostRegistration Registration(
        IReadOnlyList<McpToolSpec> tools, IReadOnlyDictionary<string, McpGeneratedToolAccess> rows) =>
        new("apil104.visibility", nameof(VisibilityHost), _ => new VisibilityHost(tools, rows));

    internal static ApiLiteMcpHostRegistration StandardRegistration() =>
        Registration(
            Specs(Open, Signed, Guarded), Rows((Open, Public), (Signed, Authenticated), (Guarded, Permission)));
}
