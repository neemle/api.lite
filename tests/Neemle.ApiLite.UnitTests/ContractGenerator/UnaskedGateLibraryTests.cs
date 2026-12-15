using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.ServedLibraryTests;
using static Neemle.ApiLite.Tests.UnaskedGateTests;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class UnaskedGateLibraryTests
{
    private const string Id = "APILITE063";

    private const string OnAType = "it is on a type, and a gate is read from a method only; put it on each action or "
        + "tool, or remove it";

    private const string Read = "and a gate is read from the action or tool method only; put it on that method";

    private const string Derived = "it derives from the gate attribute [LibGate], and a gate is matched by its exact "
        + "class; declare it with [assembly: ApiLiteGate] or apply [LibGate]";

    private const string DerivedByLibrary = "it derives from the gate attribute [LibGate], and a gate is matched by "
        + "its exact class; assembly Lib must declare it with [assembly: ApiLiteGate] or apply [LibGate]";

    private const string LibraryGate = """
        [assembly: ApiLiteGate(typeof(LibGateAttribute), Model = "tenantId", Method = nameof(MmAccess.TenantOwner))]

        """;

    private const string Gates = """
        public class LibGateAttribute : System.Attribute { }

        public sealed class WideGateAttribute : LibGateAttribute { }

        """;

    private const string Run = "[McpTool(\"l.run\")] public Task Run() => Task.CompletedTask;";

    private static CSharpCompilation Library(string types)
    {
        var library = GeneratorCompileHarness.Compile(
            "Lib", [GeneratorCompileHarness.Parse(ModelRestHosts.Usings + Gates + types)], References);
        Assert.Empty(library.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        return library;
    }

    private static CSharpCompilation Host(MetadataReference library) =>
        Compile(Source("[McpToolHost] public partial class LibHost : McpHost;", LibraryGate), library);

    private static string Never(string carrier, string gate, string why) =>
        $"{carrier} (assembly Lib): the gate attribute [{gate}] is never asked: {why}";

    [Theory(DisplayName = "[SEC][APIL-199] APILITE063 reads the type gates of a referenced type that declares or "
        + "inherits an [McpTool], once for the type that carries it")]
    [InlineData("[LibGate] public class Tools { " + Run + " }", "Tools", "LibGate", OnAType + Reference)]
    [InlineData("[LibGate] public class Tools { " + Run + " [McpTool(\"l.two\")] public Task Two() => "
        + "Task.CompletedTask; }", "Tools", "LibGate", OnAType + Reference)]
    [InlineData("[LibGate] public class Root { } public class Tools : Root { " + Run + " }", "Root", "LibGate",
        OnAType + Reference)]
    [InlineData("public class Root { " + Run + " } [LibGate] public class Leaf : Root { }", "Leaf", "LibGate",
        OnAType + Reference)]
    [InlineData("[WideGate] public class Tools { " + Run + " }", "Tools", "WideGate",
        "it derives from the gate attribute [LibGate], and a gate is matched by its exact class; " + OnAType
        + "; on the method, put [LibGate], or declare [WideGate] with [assembly: ApiLiteGate] and put it there"
        + Reference)]
    public void A_gate_on_a_referenced_tool_type_is_reported(string types, string carrier, string gate, string why)
    {
        var diagnostic = Assert.Single(Reported(Host(Image(Library(types)))));

        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal(Never(carrier, gate, why), Message(diagnostic));
        Assert.Equal(Location.None, diagnostic.Location);
    }

    [Theory(DisplayName = "[SEC][APIL-199] APILITE063 reads the methods of a referenced tool as it reads the "
        + "compilation's")]
    [InlineData("public class Tools { [McpTool(\"l.run\")] [WideGate] public Task Run() => Task.CompletedTask; }",
        "WideGate", Derived)]
    [InlineData("public class Root { [LibGate] public virtual Task Run() => Task.CompletedTask; } public class Tools "
        + ": Root { [McpTool(\"l.run\")] public override Task Run() => Task.CompletedTask; }", "LibGate",
        "the served method carries no gate of its own; put one on it, or remove this one; or, if this method is "
        + "meant to be public, declare it with 'new' instead of 'override'" + Reference)]
    [InlineData("public class Tools { [McpTool(\"l.run\")] public Task Run([LibGate] int id) => Task.CompletedTask; }",
        "LibGate", "it is on a parameter or return value, " + Read + Reference)]
    public void A_gate_around_a_referenced_tool_is_reported(string types, string gate, string why)
    {
        var diagnostic = Assert.Single(Reported(Host(Image(Library(types)))));

        Assert.Equal(Never("Tools.Run", gate, why), Message(diagnostic));
        Assert.Equal(Location.None, diagnostic.Location);
    }

    [Fact(DisplayName = "[SEC][APIL-199] D3 the advice for a derived gate on a referenced tool builds: on the method, "
        + "declared by the host")]
    public void A_derived_gate_on_the_method_of_a_referenced_tool_builds()
    {
        const string wide = "[assembly: ApiLiteGate(typeof(WideGateAttribute), Model = \"tenantId\", "
            + "Method = nameof(MmAccess.TenantOwner))]\n";
        var library = Image(Library("public class Tools { [Authorize] [WideGate] " + Run + " }"));

        var host = Compile(
            Source("[McpToolHost] public partial class LibHost : McpHost;", LibraryGate + wide), library);

        Assert.Empty(Reported(host));
    }

    [Fact(DisplayName = "[SEC][APIL-199] D3 a derived gate on a referenced action is told the library remedy, since "
        + "the host does not generate the call; on a referenced tool the host's declaration works")]
    public void A_derived_gate_on_a_referenced_action_is_told_the_library_remedy()
    {
        const string action = "[ApiController(\"a\")] public class Api { [Authorize] [Get(\"x\")] [WideGate] "
            + "public Task Run() => Task.CompletedTask; }";

        var diagnostic = Assert.Single(Reported(Host(Image(Library(action)))));

        Assert.Equal(Never("Api.Run", "WideGate", DerivedByLibrary + Reference), Message(diagnostic));
    }

    [Theory(DisplayName = "[APIL-199] a referenced tool that carries its gate on the method, and a referenced type "
        + "with no tool in its chain, are not reported")]
    [InlineData("public class Tools { [Authorize] [LibGate] " + Run + " }")]
    [InlineData("[LibGate] public class Plain { [Authorize] public Task Run() => Task.CompletedTask; }")]
    [InlineData("[LibGate] public class Plain { } public class Tools { " + Run + " }")]
    [InlineData("[LibGate] public interface IPlain { } public class Tools { " + Run + " }")]
    [InlineData("public class Outer { [LibGate] public class Tools { " + Run + " } }")]
    public void Another_referenced_type_is_not_reported(string types) =>
        Assert.Empty(Reported(Host(Image(Library(types)))));

    [Fact(DisplayName = "[SEC][APIL-199] APILITE063 gives a project reference no location either")]
    public void A_project_reference_has_no_location()
    {
        var library = Library("[LibGate] public class Tools { [McpTool(\"l.run\")] public Task Run([LibGate] int id) "
            + "=> Task.CompletedTask; }");

        var reported = Reported(Host(library.ToMetadataReference()));

        Assert.Equal(2, reported.Length);
        Assert.All(reported, diagnostic => Assert.Equal(Location.None, diagnostic.Location));
    }

    [Fact(DisplayName = "[SEC][APIL-199] a host that serves a referenced tool class that carries a gate does not "
        + "build")]
    public void A_served_library_tool_class_with_a_gate_fails_the_host()
    {
        var library = GeneratorCompileHarness.Compile("Lib", [GeneratorCompileHarness.Parse(
            ModelRestHosts.Usings + Gates
            + ModelMcpRun.Head.Replace("[McpToolHost]", "", StringComparison.Ordinal)
                .Replace(ModelMcpRun.Host, "", StringComparison.Ordinal)
            + """
                [LibGate]
                [Authorize]
                public class LibTools
                {
                    [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
                    [McpTool("l.run", Description = "d", Mask = "Masked", View = typeof(ThingView),
                        Serialized = typeof(MmJson))]
                    public Task<Outcome<Thing>> Run(Guid tenantId) => Act.Run();
                }
            }
            """)], References);
        var host = Compile(
            ModelRestHosts.Usings + LibraryGate + ModelMcpHosts.Models + ModelMcpHosts.Types
            + "[McpToolHost] public partial class LibHost : McpHost;", Image(library));

        var run = GeneratorCompileHarness.Run(host, new McpToolGenerator(), new RegistrationGenerator());

        Assert.Contains("LibTools", run.Text("ApiLite.McpTools.g.cs"), StringComparison.Ordinal);
        Assert.Equal(DiagnosticSeverity.Error, Assert.Single(run.Diagnostics, d => d.Id == Id).Severity);
    }
}
