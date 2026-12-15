using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class CompileTimeOnlyTests
{
    private static readonly HostShape Second = HostShape.OrgProject;

    private static readonly string[] ForbiddenInGenerated =
    [
        "GetCustomAttribute", "System.Reflection", "ApiLiteModel", "ApiLiteGate", "ApiLiteFacts", "ApiLiteDenialAudit",
        "Neemle.ApiLite.Declarations",
    ];

    public static TheoryData<string, string> Changes() => new()
    {
        { Named("Reach", Second.ReachChild), Named("Reach", Second.ReachRoot) },
        { Named("Permission", Second.PermissionRoot), "Permission = null" },
        { $"[assembly: ApiLiteFacts(typeof({Second.Facts}))]", "" },
        { $"Parent = \"{Second.Root}\", {Named("ParentOf", Second.ParentOfChild)}", "Parent = null, ParentOf = null" },
        { Named("Method", Second.GateChild), Named("Method", Second.GateRoot) },
    };

    public static TheoryData<string, string, string> Battery()
    {
        var data = new TheoryData<string, string, string>();
        foreach (var assertion in GateAssertions.All.Keys)
            foreach (var host in new[] { "lv", "org" })
                foreach (var surface in new[] { "rest", "mcp" })
                    data.Add(assertion, host, surface);
        return data;
    }

    private static string Named(string property, string method) => $"{property} = nameof({Second.Access}.{method})";

    private static string Hint(bool mcp) => mcp ? "ApiLite.McpTools.g.cs" : "ApiLite.Endpoints.g.cs";

    private static string Generate(string source, bool mcp)
    {
        var run = GateBuilds.Run("Probe" + Guid.NewGuid().ToString("N"), source, mcp);
        Assert.DoesNotContain(run.Diagnostics, d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error);
        return GateBuilds.Generated(run)[Hint(mcp)];
    }

    [Theory(DisplayName = "[APIL-185 AC5] changing one declaration changes the generated source of REST and of MCP, "
        + "and only the host's own question moves with it")]
    [MemberData(nameof(Changes))]
    public void A_changed_declaration_changes_the_generated_source(string declared, string changed)
    {
        foreach (var mcp in new[] { false, true })
        {
            var source = mcp ? HostSource.Mcp(Second) : HostSource.Rest(Second);
            var before = Generate(source, mcp);

            var after = Generate(source.Replace(declared, changed, StringComparison.Ordinal), mcp);

            Assert.Contains(declared, source, StringComparison.Ordinal);
            Assert.NotEqual(before, after);
        }
    }

    [Theory(DisplayName = "[APIL-185 AC5] the generated source asks the host's own methods directly and reads no "
        + "declaration, no attribute and no reflection at run time")]
    [InlineData("lv", "rest")]
    [InlineData("lv", "mcp")]
    [InlineData("org", "rest")]
    [InlineData("org", "mcp")]
    public void The_generated_source_asks_the_host_directly(string host, string surface)
    {
        var shape = HostShape.Named(host);
        var build = surface == "rest" ? GateBuilds.Rest(shape) : GateBuilds.Mcp(shape);

        Assert.Contains(shape.ReachRoot + "(", build.Text, StringComparison.Ordinal);
        Assert.Contains(shape.PermissionRoot + "(", build.Text, StringComparison.Ordinal);
        Assert.Contains(shape.ParentOfChild + "(", build.Text, StringComparison.Ordinal);
        foreach (var word in ForbiddenInGenerated) Assert.DoesNotContain(word, build.Text, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "[APIL-185 AC5] a host compiled with its declarations removed after generation answers every "
        + "gate assertion as before: nothing is read from the assembly at run time")]
    [MemberData(nameof(Battery))]
    public void The_assembly_without_its_declarations_answers_the_same(string assertion, string host, string surface)
    {
        var rig = GateRigs.Stripped(host, surface);

        GateAssertions.All[assertion](rig);
    }

    [Theory(DisplayName = "[APIL-185 AC5] the removed declarations are really absent from the loaded assembly, and "
        + "present in the one built with them")]
    [InlineData("lv", false)]
    [InlineData("lv", true)]
    [InlineData("org", false)]
    [InlineData("org", true)]
    public void The_stripped_assembly_holds_no_declaration(string host, bool mcp)
    {
        var shape = HostShape.Named(host);
        var plain = mcp ? GateBuilds.Mcp(shape) : GateBuilds.Rest(shape);
        var stripped = GateBuilds.WithoutDeclarations(shape, mcp);

        Assert.NotEmpty(Declarations(plain));
        Assert.Empty(Declarations(stripped));
        Assert.Equal(plain.Generated.Values.Select(Flat).Order(), stripped.Generated.Values.Select(Flat).Order());
    }

    [Theory(DisplayName = "[APIL-185 AC5] the stripped and the plain host give the same reply, the same host calls and "
        + "the same audit rows for the same requests")]
    [InlineData("org", "rest")]
    [InlineData("org", "mcp")]
    public void The_replies_are_equal(string host, string surface)
    {
        var plain = Observe(GateRigs.Create(host, surface));
        var stripped = Observe(GateRigs.Stripped(host, surface));

        Assert.Equal(plain, stripped);
    }

    private static string Flat(string text) =>
        System.Text.RegularExpressions.Regex.Replace(text, @"Gate\w+?(Rest|Mcp)(Stripped)?", "Gate$1");

    private static List<string> Observe(IGateRig rig)
    {
        var seen = new List<string>();
        foreach (var op in new[] { "root", "rootgate", "child", "childgate", "rootperm", "childperm", "plain", "note" })
        {
            rig.Set("Parent", Guid.Parse(GateAssertions.Parent));
            rig.Set("Permitted", op != "rootperm");
            rig.Calls.Clear();
            rig.Audit.Clear();
            var id = op is "child" or "childgate" or "childperm" ? GateAssertions.Child : GateAssertions.Root;
            var reply = rig.Call(op, op == "plain" ? null : id, op == "rootperm" ? GateAssertions.Item : null);
            seen.Add(string.Join(
                "|", reply.Kind, reply.Ran, reply.Facts, reply.Raw, string.Join(",", rig.Calls),
                string.Join(",", rig.Audit)));
        }

        return seen;
    }

    private static IEnumerable<string> Declarations(GateBuild build) =>
        build.Assembly.GetCustomAttributes(false).Select(a => a.GetType().FullName!)
            .Where(name => name.StartsWith("Neemle.ApiLite.Declarations.", StringComparison.Ordinal));
}
