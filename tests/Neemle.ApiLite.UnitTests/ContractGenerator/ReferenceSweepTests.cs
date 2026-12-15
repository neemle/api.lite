using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.RemedyRun;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ReferenceSweepTests
{
    private const string Reference = "; fix that assembly or remove the reference";

    private const string Declared = PlacementRun.Model + PlacementRun.Gates;

    private const string Run = "public Task<Outcome<Thing>> Run(Guid tenantId) => " + Done + "; }\n";

    private const string Plain = "public class Tools { [McpTool(\"a.x\")] public Task<Outcome<Thing>> Run() => " + Done
        + "; }\n";

    private static string Written(string attributes) => "public class Tools { " + Tool + attributes + Run;

    private static string[] Errors(string attributes, bool referenced) =>
        Errors(Written(attributes), Declared, referenced);

    private static string[] Errors(string types, string head, bool referenced)
    {
        if (!referenced) return PlacementRun.Build("Host", head + Hosting + types).Errors;
        var shop = PlacementRun.Library("Shop", types);
        return PlacementRun.Build("Host", head + Hosting, shop).Errors;
    }

    private static string[] OpenApiErrors(string source, params PlacementRun.Unit[] libraries)
    {
        var platform = GeneratorCompileHarness.PlatformReferencesWith(
            [Path.Combine(AppContext.BaseDirectory, "Neemle.ApiLite.Runtime.dll")]);
        var references = libraries.Prepend(PlacementRun.Kit).SelectMany(u => u.Closure()).DistinctBy(u => u.Name)
            .Select(u => u.Reference);
        var compilation = GeneratorCompileHarness.Compile(
            "Host", PlacementRun.Usings + source, [.. platform, .. references]);
        return [.. GeneratorCompileHarness.Run(compilation, new OpenApiGenerator()).Diagnostics
            .Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.Id + ": " + d.GetMessage())];
    }

    private static string Only(string[] errors, string id) =>
        Assert.Single(errors, e => e.StartsWith(id, StringComparison.Ordinal));

    [Theory(DisplayName = "[SEC][APIL-199] D1 a library tool that authenticates nobody is named with its assembly and "
        + "told the library remedy; an own tool is not")]
    [InlineData("[K.Keep] [McpAccess(McpAccessClass.Bound, Model = \"tenantId\", Arg = \"tenantId\")] ",
        "the gate attribute [Keep] is never asked: the tool authenticates nobody; add [Authorize]")]
    [InlineData("[McpAccess(McpAccessClass.Bound, Model = \"tenantId\", Arg = \"tenantId\")] ",
        "the gate attribute [McpAccess] is never asked: the tool authenticates nobody, so its model is never asked")]
    public void A_tool_that_authenticates_nobody(string attributes, string start)
    {
        var referenced = Only(Errors(attributes, referenced: true), "APILITE063");
        var own = Only(Errors(attributes, referenced: false), "APILITE063");

        Assert.StartsWith("APILITE063: Tools.Run ([McpTool(\"a.x\")]) (assembly Shop_", referenced,
            StringComparison.Ordinal);
        Assert.Contains("): " + start, referenced, StringComparison.Ordinal);
        Assert.EndsWith(Reference, referenced, StringComparison.Ordinal);
        Assert.StartsWith("APILITE063: Tools.Run ([McpTool(\"a.x\")]): " + start, own, StringComparison.Ordinal);
        Assert.DoesNotContain("fix that assembly", own, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][APIL-199] D1 an MCP refusal of a library tool names the assembly and ends with the "
        + "library remedy, an own one does not")]
    public void A_refused_library_tool()
    {
        var referenced = Only(Errors(Plain, "", referenced: true), "APILITE007");
        var own = Only(Errors(Plain, "", referenced: false), "APILITE007");

        Assert.StartsWith("APILITE007: Tools.Run ([McpTool(\"a.x\")]) (assembly Shop_", referenced,
            StringComparison.Ordinal);
        Assert.EndsWith("messages must not reach MCP" + Reference, referenced, StringComparison.Ordinal);
        Assert.EndsWith("messages must not reach MCP", own, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][APIL-199] D1 an access refusal of a library tool ends with the library remedy, an own "
        + "one does not")]
    public void An_unclassified_library_tool()
    {
        var referenced = Only(Errors(Written("[Authorize] "), Declared, referenced: true), "APILITE0");
        var own = Only(Errors(Written("[Authorize] "), Declared, referenced: false), "APILITE0");

        Assert.EndsWith(Reference, referenced, StringComparison.Ordinal);
        Assert.Contains("(assembly Shop_", referenced, StringComparison.Ordinal);
        Assert.DoesNotContain("fix that assembly", own, StringComparison.Ordinal);
        Assert.DoesNotContain("(assembly", own, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][APIL-199] D1 a tool name a library declares twice with the host is told the library "
        + "remedy, two own declarations are not")]
    public void A_tool_declared_twice_with_a_library()
    {
        const string again = "public class Again { [McpTool(\"a.x\")] public Task<Outcome<Thing>> Run() => " + Done
            + "; }\n";
        var shop = PlacementRun.Library("Shop", Plain);

        var referenced = Only(PlacementRun.Build("Host", Hosting + again, shop).Errors, "APILITE010");
        var own = Only(PlacementRun.Build("Host", Hosting + again + Plain).Errors, "APILITE010");

        Assert.EndsWith("hand-written until the selection is expressible here" + Reference, referenced,
            StringComparison.Ordinal);
        Assert.Contains($"(Again.Run, Tools.Run (assembly {shop.Name}))", referenced, StringComparison.Ordinal);
        Assert.EndsWith("hand-written until the selection is expressible here.", own, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][APIL-199] D1 an [ApiParam] that a library property carries and no tool publishes is "
        + "told the library remedy, an own one is not")]
    public void A_library_property_no_tool_publishes()
    {
        const string types = "public sealed class Body { [ApiParam(\"d\")] public string? Name { get; set; } }\n";

        var referenced = Only(Errors(types, "", referenced: true), "APILITE014");
        var own = Only(Errors(types, "", referenced: false), "APILITE014");

        Assert.EndsWith("or drop the declaration" + Reference, referenced, StringComparison.Ordinal);
        Assert.StartsWith("APILITE014: 'Body.Name (assembly Shop_", referenced, StringComparison.Ordinal);
        Assert.EndsWith("or drop the declaration.", own, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][APIL-199] D2 a configured-map refusal on a library body bound by an own action names "
        + "the assembly and ends with the library remedy, an own body does not")]
    public void A_configured_map_refusal_on_a_library_body()
    {
        const string body = "public sealed class Body { [McpConfiguredMap] public string? Name { get; set; } }\n";
        const string api = "[ApiController(\"a\")] public class Api { [Authorize] [Post(\"x\")] "
            + "public Task<IResult> Run(Body body) => " + Ran + "; }\n";
        var shop = PlacementRun.Library("Shop", body);

        var referenced = Only(OpenApiErrors(api, shop), "APILITE017");
        var own = Only(OpenApiErrors(api + body), "APILITE017");

        Assert.StartsWith($"APILITE017: 'Body.name (assembly {shop.Name})' carries [McpConfiguredMap]", referenced,
            StringComparison.Ordinal);
        Assert.EndsWith(Reference, referenced, StringComparison.Ordinal);
        Assert.StartsWith("APILITE017: 'Body.name' carries [McpConfiguredMap]", own, StringComparison.Ordinal);
        Assert.DoesNotContain("fix that assembly", own, StringComparison.Ordinal);
    }
}
