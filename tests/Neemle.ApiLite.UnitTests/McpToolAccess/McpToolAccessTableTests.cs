using Xunit;
using static Neemle.ApiLite.Tests.McpSecurityHarness;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class McpToolAccessTableTests
{
    private const string P = "items.write";

    private static readonly (string Tool, bool Authorize, string? Permission, bool Bound)[] Expected =
    [
        ("access.optional", true, null, true),
        ("access.public", false, null, false),
        ("access.same", true, P, true),
        ("access.scope", true, null, true),
        ("access.scopes", true, P, true),
        ("access.tenant", true, null, true),
        ("access.text", true, null, true),
        ("access.two", true, null, true),
        ("class.a", true, null, false),
        ("class.b", true, null, false),
        ("derived.ping", false, null, false),
        ("mixed.auth", true, null, false),
        ("mixed.current", true, null, false),
        ("mixed.perm", true, P, false),
        ("mixed.public", false, null, false),
        ("open.ping", false, null, false),
        ("order.all", true, P, true),
        ("perm.null", true, "", false),
        ("role.either", true, null, true),
        ("role.member", true, null, true),
        ("role.mutate", true, null, true),
        ("role.noauth", false, null, false),
        ("role.owner", true, null, true),
        ("scope.audit", true, P, true),
        ("scope.both", true, P, true),
        ("scope.perm", true, P, true),
        ("tenant.denied", true, P, true),
        ("tenant.noentity", true, P, true),
        ("tenant.optional", true, P, true),
        ("tenant.perm", true, P, true),
        ("tenant.two", true, P, true),
    ];

    private static string Rows(IEnumerable<(string Tool, bool Authorize, string? Permission, bool Bound)> rows) =>
        string.Join("\n", rows.Select(r => $"{r.Tool} {r.Authorize} {r.Permission ?? "-"} {r.Bound}"));

    private static string Rows(IReadOnlyDictionary<string, McpGeneratedToolAccess> table) =>
        Rows(table.OrderBy(r => r.Key, StringComparer.Ordinal)
            .Select(r => (r.Key, r.Value.Authorize, r.Value.Permission, r.Value.ResourceBound)));

    [Fact(DisplayName = "[SEC][UC-042][APIL-174] the emitted ToolAccess table of the standard fixture equals the "
        + "literal rows: unprotected, [Authorize], [CurrentUser], [RequirePermission], permission plus resource "
        + "argument, and every role gate with ResourceBound true")]
    public void The_table_equals_the_literal_rows()
    {
        var table = McpToolAccessProbe.Table(DeclaredFixture);

        Assert.Equal(Rows(Expected), Rows(table));
    }

    [Fact(DisplayName = "[SEC][UC-042][APIL-174] the table is the same over the plain fixture, whose permission is "
        + "asked of IAuthorizer: the declared model service does not change a row")]
    public void The_plain_fixture_has_the_same_rows()
    {
        var table = McpToolAccessProbe.Table(DeclaredPlainFixture);

        Assert.Equal(Rows(Expected), Rows(table));
    }

    private const string SkipTools = """
        [ApiController("skipped", SkipResourceGates = true)]
        public class SkippedTools
        {
            [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
            [McpTool("skip.open", Description = "d", Mask = "m", View = typeof(ThingView),
                Serialized = typeof(SecJson))]
            public Task<Outcome<Thing>> Open() => Act.Run();

            [RequirePermission("p")]
            [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
            [McpTool("skip.perm", Description = "d", Mask = "m", View = typeof(ThingView),
                Serialized = typeof(SecJson))]
            public Task<Outcome<Thing>> Perm() => Act.Run();

            [Authorize]
            [SecOwner]
            [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
            [McpTool("skip.owner", Description = "d", Mask = "m", View = typeof(ThingView),
                Serialized = typeof(SecJson))]
            public Task<Outcome<Thing>> Owner(Guid tenantId) => Act.Run();
        }
        """;

    [Fact(DisplayName = "[SEC][UC-042][APIL-174] a controller that skips the resource gates declares its tools as "
        + "their attributes say")]
    public void A_skip_controller_tool_is_declared_as_its_attributes_say()
    {
        var built = PortedDeclaredFixtures.LoadAll(DeclaredVariant(SkipTools), "SecAccessSkip");

        var table = McpToolAccessProbe.Table(built);

        Assert.Equal(
            Rows([
                ("skip.open", false, null, false), ("skip.owner", true, null, true), ("skip.perm", true, "p", false),
            ]),
            Rows(table));
    }

    private const string Unordered = """
        public class Zeta
        {
            [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
            [McpTool("z.last", Description = "d", Mask = "m", View = typeof(ThingView), Serialized = typeof(SecJson))]
            public Task<Outcome<Thing>> Last() => Act.Run();

            [Authorize]
            [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
            [McpTool("m.middle", Description = "d", Mask = "m", View = typeof(ThingView),
                Serialized = typeof(SecJson))]
            public Task<Outcome<Thing>> Middle() => Act.Run();
        }

        public class Cased
        {
            [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
            [McpTool("a.early", Description = "d", Mask = "m", View = typeof(ThingView),
                Serialized = typeof(SecJson))]
            public Task<Outcome<Thing>> Early() => Act.Run();

            [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
            [McpTool("B.late", Description = "d", Mask = "m", View = typeof(ThingView),
                Serialized = typeof(SecJson))]
            public Task<Outcome<Thing>> Late() => Act.Run();
        }

        public class Alpha
        {
            [RequirePermission("p")]
            [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
            [McpTool("a.first", Description = "d", Mask = "m", View = typeof(ThingView),
                Serialized = typeof(SecJson))]
            public Task<Outcome<Thing>> First() => Act.Run();
        }
        """;

    private static string TableText(string registration)
    {
        const string start = "ApiLiteToolAccess =";
        var at = registration.IndexOf(start, StringComparison.Ordinal);
        Assert.True(at >= 0, "the host declares no ToolAccess table:\n" + registration);
        var end = registration.IndexOf(';', at);
        return registration[at..end];
    }

    [Fact(DisplayName = "[APIL-174] two compilations of a fixture give byte-identical table text, and the rows are in "
        + "ordinal order (uppercase before lowercase) of the tool name whatever the declaration order")]
    public void The_table_is_deterministic_and_ordinal()
    {
        var first = TableText(Compile(DeclaredVariant(Unordered)).RegistrationText);
        var second = TableText(Compile(DeclaredVariant(Unordered)).RegistrationText);

        Assert.Equal(first, second);
        var names = System.Text.RegularExpressions.Regex.Matches(first, "\\[\"([^\"]+)\"\\]")
            .Select(m => m.Groups[1].Value).ToArray();
        Assert.Equal(["B.late", "a.early", "a.first", "m.middle", "z.last"], names);
    }

    [Fact(DisplayName = "[APIL-174] the generated host differs from a host without a table by exactly one override, "
        + "ToolAccess, over the members it declared before")]
    public void The_host_gains_one_override()
    {
        var host = DeclaredFixture.Assembly.GetType("Sec.SecMcp")!;
        const System.Reflection.BindingFlags all = System.Reflection.BindingFlags.Instance
            | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public
            | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly;

        var overrides = host.GetProperties(all).Where(p => p.GetMethod!.GetBaseDefinition() != p.GetMethod)
            .Select(p => p.Name)
            .Concat(host.GetMethods(all).Where(m => !m.IsSpecialName && m.GetBaseDefinition() != m).Select(m => m.Name))
            .Order(StringComparer.Ordinal).ToArray();
        var fields = host.GetFields(all).Select(f => f.Name)
            .Where(n => n.StartsWith("ApiLite", StringComparison.Ordinal)).Order(StringComparer.Ordinal).ToArray();

        // ApiLiteRefused: the fixture declares a denial audit, so its host hands the library's refusals to it
        // (APIL-137).
        Assert.Equal(
            ["ApiLiteRefused", "Catalogue", "Dispatch", "OutputSchemas", "RequiresAuthentication", "ToolAccess"],
            overrides);
        Assert.Equal(["ApiLiteCatalogue", "ApiLiteOutputSchemas", "ApiLiteToolAccess"], fields);
    }
}
