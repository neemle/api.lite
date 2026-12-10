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
        { "ApiLite.Endpoints.g.cs", "6322e88664c12ad1a49bdcc6008d3a7fab1a5f6422c3df5e6fda510465e3e1af" },
        { "ApiLite.JsonCodecs.g.cs", "c92906eedb01f7d190f14f6cef0d15354037968e599ae5f20d1e55a5d4c35b70" },
        { "ApiLite.McpRegistration.g.cs", "00c9a865573778d03f64c507cdac93fde4e229f2203066203d8f367e7da2e827" },
        { "ApiLite.OpenApi.g.cs", "44517b301dbbe6bd42c108aec815de5c1ded641c6568dae6fc2f40e1e1ba826e" },
        { "ApiLite.Registration.g.cs", "8c5818046bf2cba89b73cadaf4f464a8e085774b027596cc773d10b3ee334f78" },
        { "ApiLite.SeenMembers.g.cs", "81107a50db4bb10a0675fc0b4615d0ea22d8d1164bcf2e46da9f25e474ac32b9" },
    };

    private const string ToolsListGolden = "794acf0e28bded54a3ad1ef74c7b125320151b48720d8257df2bb00ddd3468f3";

    // The wrapper of the form the demo is in now (the host declares no model: Free), and the one it was in before the five
    // [McpTenancy] lines went (Legacy: one admission guard per tool).
    private const string McpToolsGolden = "adc43ed9631c001a8335edf3fdd3c4004392b4609c754160c7bdf95eaa12a4ae";

    private const string McpToolsBefore = "45ae95b37f0cf9b6f3200db8ed43517e305f6062982cc01ff6dcacf359fd39c8";

    private const string TenancyLine = "    [McpTenancy(McpTenancyClass.TenantFree, Reason = \"the demo has no tenants\")]\n";

    private const string AdmissionGuard = "AdmitTenancy(";

    [Theory(DisplayName = "the demo's generated REST, OpenAPI, codec, validator and registration sources are "
        + "byte-identical to the ones the tree generated before APIL-192")]
    [MemberData(nameof(Unchanged))]
    public void A_generated_source_is_unchanged(string hint, string hash)
    {
        var generated = DemoBuild.Demo.Generated;

        Assert.Equal(hash, DemoBuild.Hash(generated[hint]));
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
        Assert.Equal(ToolsListGolden, DemoBuild.Hash(DemoBuild.ToolsList(DemoBuild.Demo)));
    }

    [Fact(DisplayName = "the demo's MCP wrapper is the golden of the tree and holds no admission guard")]
    public void The_wrapper_is_the_golden()
    {
        var wrapper = DemoBuild.Demo.Generated["ApiLite.McpTools.g.cs"];

        Assert.Equal(McpToolsGolden, DemoBuild.Hash(wrapper));
        Assert.DoesNotContain(AdmissionGuard, wrapper, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "with the five [McpTenancy] lines put back the demo generates exactly the sources it did "
        + "before: the wrapper then holds one Legacy admission guard per tool and nothing else differs")]
    public void The_five_lines_account_for_the_whole_difference()
    {
        var sources = new[] { "demo/Items.cs", "demo/Fields.cs", "demo/Auth.cs" }
            .Select(f => (f, DemoBuild.Source(f).Replace(
                "    [McpTool(", TenancyLine + "    [McpTool(", StringComparison.Ordinal)))
            .ToArray();

        var generated = DemoBuild.Generated(DemoBuild.Generate(sources));

        Assert.Equal(McpToolsBefore, DemoBuild.Hash(generated["ApiLite.McpTools.g.cs"]));
        Assert.Equal(5, generated["ApiLite.McpTools.g.cs"].Split(AdmissionGuard).Length - 1);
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
