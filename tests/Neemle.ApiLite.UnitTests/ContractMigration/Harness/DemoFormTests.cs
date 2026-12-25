using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-192: the demo declares no access on any tool (the no-model form), and everything it serves is unchanged. The
// goldens below were captured on the tree BEFORE the five [McpTenancy] lines of the demo were removed; they are the
// proof APIL-199 (AC6) and APIL-184 (AC4) reuse for "byte-identical to before". The one generated file that differs is
// the MCP wrapper: the host that declares no model and no tenancy attribute is in the Free form, which emits no
// admission guard where the Legacy form emitted one per tool.
[Trait("Layer", "Unit")]
public sealed class DemoFormTests
{
    public static TheoryData<string, string> Unchanged => new()
    {
        { "ApiLite.Endpoints.g.cs", "25a9b84f764f67cbcdfd9a88498e3f2cfc078a7eb1c5bfc37203888f245a6697" },
        { "ApiLite.JsonCodecs.g.cs", "c92906eedb01f7d190f14f6cef0d15354037968e599ae5f20d1e55a5d4c35b70" },
        { "ApiLite.McpRegistration.g.cs", "da5108b55e61d6776a6b5d9f6805a6cb14509dfc7f5ac318dfa68bc239dac3e0" },
        { "ApiLite.OpenApi.g.cs", "6ff3f47eaa0deed3be7b798463e93ec5381c6cf1d7b0de37b4632457fec73a85" },
        { "ApiLite.Registration.g.cs", "8c5818046bf2cba89b73cadaf4f464a8e085774b027596cc773d10b3ee334f78" },
        { "ApiLite.SeenMembers.g.cs", "81107a50db4bb10a0675fc0b4615d0ea22d8d1164bcf2e46da9f25e474ac32b9" },
    };

    private const string ToolsListGolden = "794acf0e28bded54a3ad1ef74c7b125320151b48720d8257df2bb00ddd3468f3";

    private const string McpToolsGolden = "061475bcd2e0747d05f4f0d2618a634659299fce2b197341018c95462ded28c0";

    private const string TenancyLine = "    [McpTenancy(McpTenancyClass.TenantFree, Reason = \"the demo has no tenants\")]\n";

    private const string AdmissionGuard = "AdmitTenancy(";

    [Theory(DisplayName = "the demo's generated REST, OpenAPI, codec, validator and registration sources are "
        + "byte-identical to the ones the tree generated before APIL-192")]
    [MemberData(nameof(Unchanged))]
    public void A_generated_source_is_unchanged(string hint, string hash)
    {
        var generated = DemoBuild.Demo.Generated;

        var actual = DemoBuild.Hash(generated[hint]);
        Assert.True(string.Equals(hash, actual, StringComparison.Ordinal), "GOLDEN " + hint + " " + actual);
    }

    [Fact(DisplayName = "the demo generates these files and no other")]
    public void No_file_appears_or_goes()
    {
        var names = DemoBuild.Demo.Generated.Keys.Order(StringComparer.Ordinal).ToArray();

        Assert.Equal(
            Unchanged.Select(r => (string)r[0]).Append("ApiLite.McpTools.g.cs").Order(StringComparer.Ordinal).ToArray(),
            names);
    }

    [Fact(DisplayName = "tools/list of the demo's host is byte-identical to the wire text before APIL-192")]
    public void Tools_list_is_unchanged()
    {
        var actual = DemoBuild.Hash(DemoBuild.ToolsList(DemoBuild.Demo));
        Assert.True(string.Equals(ToolsListGolden, actual, StringComparison.Ordinal), "GOLDEN tools-list " + actual);
    }

    [Fact(DisplayName = "the demo's MCP wrapper is the golden of the tree and holds no admission guard")]
    public void The_wrapper_is_the_golden()
    {
        var wrapper = DemoBuild.Demo.Generated["ApiLite.McpTools.g.cs"];

        var actual = DemoBuild.Hash(wrapper);
        Assert.True(
            string.Equals(McpToolsGolden, actual, StringComparison.Ordinal),
            "GOLDEN ApiLite.McpTools.g.cs " + actual);
        Assert.DoesNotContain(AdmissionGuard, wrapper, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[APIL-199] with the five [McpTenancy] lines put back the demo generates the goldens: no "
        + "generator reads the attribute")]
    public void The_five_tenancy_lines_change_nothing()
    {
        var sources = new[] { "demo/Items.cs", "demo/Fields.cs", "demo/Auth.cs" }
            .Select(f => (f, DemoBuild.Source(f).Replace(
                "    [McpTool(", TenancyLine + "    [McpTool(", StringComparison.Ordinal)))
            .ToArray();

        var generated = DemoBuild.Generated(DemoBuild.Generate(sources));

        Assert.Equal(McpToolsGolden, DemoBuild.Hash(generated["ApiLite.McpTools.g.cs"]));
        foreach (var row in Unchanged)
            Assert.Equal((string)row[1], DemoBuild.Hash(generated[(string)row[0]]));
    }

    [Fact(DisplayName = "no source of the demo or of the pack consumer names an access declaration: the no-model form")]
    public void No_source_declares_an_access()
    {
        var named = new[] { "demo", Path.Combine("tests", "PackConsumer") }
            .SelectMany(top => Directory.EnumerateFiles(
                Path.Combine(LibraryTree.Root, top), "*.cs", SearchOption.AllDirectories))
            .Where(f => !f.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj"))
            .Where(f => new[] { "McpTenancy", "TenantFree", "McpAccess" }.Any(
                word => File.ReadAllText(f).Contains(word, StringComparison.Ordinal)))
            .Select(f => Path.GetRelativePath(LibraryTree.Root, f))
            .ToArray();

        Assert.Empty(named);
    }
}
