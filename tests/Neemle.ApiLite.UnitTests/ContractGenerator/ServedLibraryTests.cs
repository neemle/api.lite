using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.SweptAccessTests;
using static Neemle.ApiLite.Tests.UnaskedGateTests;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ServedLibraryTests
{
    private const string OnAType = "it is on a type, and a gate is read from a method only; put it on each action or "
        + "tool, or remove it";

    private const string OnTheAssembly = "it is on the assembly, and a gate is read from the action or tool method "
        + "only; put it on that method";

    private const string OnTheModule = "it is on the module, and a gate is read from the action or tool method only; "
        + "put it on that method";

    private const string ToolUndeclared = "assembly Lib declares it with [assembly: ApiLiteGate] but this project, "
        + "which generates the call, does not; declare the model and the gate here";

    private const string PublicToolUndeclared = ToolUndeclared + " and give the tool [Authorize] and an [McpAccess] "
        + "that asks about 'tenantId' (replacing an Unscoped one) in Lib, or remove the reference to Lib";

    private const string NoGate = "the served method carries no gate of its own; put one on it, or remove this one";

    private const string NoPermission = "the served method carries no permission of its own; put one on it, or "
        + "remove this one";

    private const string Replace = "; or, if this method is meant to be public, declare it with 'new' instead of "
        + "'override'";

    private const string ActionUndeclared = "assembly Lib generates the endpoint and does not declare it with "
        + "[assembly: ApiLiteGate]; declare the model and the gate there";

    private const string UnroutedUndeclared = ActionUndeclared + " and give the action a route that names 'tenantId', "
        + "or remove the reference to Lib";

    internal const string Reference = "; fix that assembly or remove the reference";

    internal const string HostsTools = "[McpToolHost] public partial class LibHost : McpHost; ";

    internal const string LibraryGate = """
        [assembly: ApiLiteGate(typeof(LibGateAttribute), Model = "tenantId", Method = nameof(MmAccess.TenantOwner))]

        """;

    private const string OwnDeclaration = """
        [assembly: Neemle.ApiLite.Declarations.ApiLiteGate(typeof(LibGateAttribute), Model = "tenantId",
            Method = "TenantOwner")]

        """;

    private const string Gates = "public class LibGateAttribute : System.Attribute { } ";

    private const string Ret = "Task Run() => Task.CompletedTask;";

    private const string Tool = "[McpTool(\"l.run\")] public " + Ret;

    private const string VirtualTool = "[McpTool(\"l.run\")] public virtual " + Ret;

    private const string Kept = "public override " + Ret;

    private const string Verb = "[Authorize] [Get(\"x\")] ";

    internal static CSharpCompilation Library(string types, string head = "")
    {
        var library = GeneratorCompileHarness.Compile(
            "Lib", [GeneratorCompileHarness.Parse(ModelRestHosts.Usings + head + Gates + types)], References);
        Assert.Empty(library.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        return library;
    }

    internal static MetadataReference Image(CSharpCompilation library)
    {
        using var image = new MemoryStream();
        var emitted = WithEndpoints(library).Emit(image);
        Assert.True(emitted.Success, string.Join(" | ", emitted.Diagnostics));
        return MetadataReference.CreateFromImage(image.ToArray());
    }

    internal static CSharpCompilation WithEndpoints(CSharpCompilation library) => library.AddSyntaxTrees(
        GeneratorCompileHarness.Parse(
            "namespace Neemle.ApiLite.Generated { public static class "
            + ApiGenerator.AsmToken(library) + "Endpoints; }"));

    private static Diagnostic Refused(string types, string host, string gates, string head = "") =>
        Assert.Single(Reported(Compile(Source(host, gates), Image(Library(types, head)))));

    private static void Unlocated(Diagnostic diagnostic, string carrier, string gate, string why)
    {
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal(Never(carrier, gate, why), Message(diagnostic));
        Assert.Equal(Location.None, diagnostic.Location);
    }

    [Theory(DisplayName = "[SEC][APIL-199] APILITE063 reads every declaration of a referenced assembly that a served "
        + "tool call passes through")]
    [InlineData("public class Tools { [LibGate] public Tools() { } " + Tool + " }", "",
        "Tools.Tools() (assembly Lib)", "LibGate", NotServed)]
    [InlineData("public interface IRuns { [LibGate] Task Run(); } public class Tools : IRuns { " + Tool + " }", "",
        "Tools.Run (assembly Lib)", "LibGate", NoGate)]
    [InlineData("public class Root { " + VirtualTool + " } public class Tools : Root { [LibGate] " + Kept + " }", "",
        "Tools.Run (assembly Lib)", "LibGate", NotServed)]
    [InlineData("public class Root { [RequirePermission(\"p\")] public virtual " + Ret + " } public class Tools : "
        + "Root { [McpTool(\"l.run\")] " + Kept + " }", "", "Tools.Run (assembly Lib)", "RequirePermission",
        NoPermission + Replace)]
    [InlineData("public interface IRuns { Task Run([LibGate] int id); } public class Tools : IRuns { "
        + "[McpTool(\"l.run\")] public Task Run(int id) => Task.CompletedTask; }", "", "Tools.Run (assembly Lib)",
        "LibGate", NoGate)]
    [InlineData("public interface IRuns { [LibGate] Task Run(); } public class Root { " + Tool + " } public class "
        + "Leaf : Root, IRuns { }", "", "Root.Run (assembly Lib)", "LibGate", NoGate)]
    [InlineData("[LibGate] public interface IOwnerOnly { } public class Tools : IOwnerOnly { " + Tool + " }", "",
        "IOwnerOnly (assembly Lib)", "LibGate", OnAType)]
    [InlineData("[LibGate] public interface IOwnerOnly { } public class Root { " + Tool + " } public class Leaf : "
        + "Root, IOwnerOnly { }", "", "IOwnerOnly (assembly Lib)", "LibGate", OnAType)]
    [InlineData("public class Tools { " + Tool + " }", "[assembly: LibGate] ", "Lib (assembly Lib)", "LibGate",
        OnTheAssembly)]
    [InlineData("public class Tools { " + Tool + " }", "[module: LibGate] ", "Lib (assembly Lib)", "LibGate",
        OnTheModule)]
    public void A_gate_a_served_tool_passes_through_is_refused(
        string types, string head, string carrier, string gate, string why) =>
        Unlocated(Refused(types, HostsTools, LibraryGate, head), carrier, gate, why + Reference);

    [Theory(DisplayName = "[SEC][APIL-199] D3 a derived gate on the assembly of a reference is told to put it on the "
        + "methods, for a tool library and a REST library alike")]
    [InlineData("public class Tools { " + Tool + " }", "")]
    [InlineData("[ApiController(\"a\")] public class Api { " + Verb + "public " + Ret + " }", "")]
    public void A_derived_gate_on_a_referenced_assembly(string types, string host) =>
        Unlocated(
            Refused("public sealed class WideAttribute : LibGateAttribute { } " + types, host + HostsTools,
                LibraryGate, "[assembly: Wide] "),
            "Lib (assembly Lib)", "Wide", "it derives from the gate attribute [LibGate], and a gate is matched by its "
            + "exact class; " + OnTheAssembly + "; on the method, put [LibGate], or declare [Wide] with [assembly: "
            + "ApiLiteGate] and put it there" + Reference);

    [Fact(DisplayName = "[SEC][APIL-199] APILITE063 refuses a gate a host puts on an override of a library tool, at "
        + "the attribute")]
    public void A_host_override_of_a_library_tool_is_refused()
    {
        var source = Source(
            HostsTools + "public class Secured : Tools { [LibGate] " + Kept + " }", LibraryGate);
        var library = Image(Library("public class Tools { " + VirtualTool + " }"));

        var diagnostic = Assert.Single(Reported(Compile(source, library)));

        Assert.Equal(Never("Secured.Run", "LibGate", NotServed), Message(diagnostic));
        Assert.Equal("LibGate", Marked(source, diagnostic));
    }

    [Theory(DisplayName = "[SEC][APIL-199] APILITE063 reads the referenced types and methods behind a host's own "
        + "served method")]
    [InlineData("[LibGate] public interface IOwnerOnly { }",
        "public class H : IOwnerOnly { [McpTool(\"h.run\")] public " + Ret + " }", "IOwnerOnly (assembly Lib)",
        "LibGate", OnAType + Reference)]
    [InlineData("public class LibBase { [LibGate] public virtual " + Ret + " }",
        "public class H : LibBase { [McpTool(\"h.run\")] " + Kept + " }", "H.Run", "LibGate", NoGate + Replace)]
    [InlineData("public class LibBase { [RequirePermission(\"p\")] public virtual " + Ret + " }",
        "public class H : LibBase { [McpTool(\"h.run\")] " + Kept + " }", "H.Run", "RequirePermission",
        NoPermission + Replace)]
    public void A_gate_behind_an_own_served_method_is_refused(
        string types, string host, string carrier, string gate, string why) =>
        Unlocated(Refused(types, host, LibraryGate), carrier, gate, why);

    [Theory(DisplayName = "[SEC][APIL-199] APILITE063 refuses a gate on a referenced tool that only its own assembly "
        + "declares, since the host generates the tool")]
    [InlineData("public class Tools { [LibGate] " + Tool + " }", "Tools.Run (assembly Lib)", PublicToolUndeclared)]
    [InlineData("[LibGate] public class Tools { " + Tool + " }", "Tools (assembly Lib)", OnAType + Reference)]
    public void A_gate_only_the_library_declares_is_refused(string types, string carrier, string why) =>
        Unlocated(Refused(types, HostsTools, "", OwnDeclaration), carrier, "LibGate", why);

    [Theory(DisplayName = "[SEC][APIL-199] APILITE063 reads the verbs of a referenced controller")]
    [InlineData("[ApiController(\"a\")] public class Api { " + Verb + "[LibGate] public " + Ret + " }",
        "Api.Run (assembly Lib)", UnroutedUndeclared)]
    [InlineData("public class Outer { [ApiController(\"a\")] public class Api { " + Verb + "[LibGate] public " + Ret
        + " } }", "Outer.Api.Run (assembly Lib)", UnroutedUndeclared)]
    [InlineData("public class Root { [LibGate] public virtual " + Ret + " } [ApiController(\"a\")] public class Api "
        + ": Root { " + Verb + Kept + " }", "Api.Run (assembly Lib)", NoGate + Replace + Reference)]
    [InlineData("[LibGate] [ApiController(\"a\")] public class Api { " + Verb + "public " + Ret + " }",
        "Api (assembly Lib)", OnAType + Reference)]
    public void A_gate_around_a_referenced_action_is_refused(string types, string carrier, string why) =>
        Unlocated(Refused(types, "", LibraryGate), carrier, "LibGate", why);

    [Theory(DisplayName = "[APIL-199] APILITE063 is quiet for a gate that the assembly which generates the call "
        + "declares on the served method")]
    [InlineData("public class Tools { [Authorize] [LibGate] " + Tool + " }", HostsTools, LibraryGate)]
    [InlineData("[ApiController(\"a\")] public class Api { " + Verb + "[LibGate] public " + Ret + " }", "",
        "")]
    [InlineData("[ApiController(\"a\")] public class Api { " + Verb + "[LibGate] public " + Ret + " }", "",
        LibraryGate)]
    public void A_gate_its_generator_declares_is_not_reported(string types, string host, string gates) =>
        Assert.Empty(Reported(Compile(Source(host, gates), Image(Library(types, OwnDeclaration)))));

    [Theory(DisplayName = "[SEC][APIL-199] D1 the advice for a derived gate behind a served method builds: the exact "
        + "gate on the served method, declared where the call is generated")]
    [InlineData("public class B { [Wide] public virtual " + Ret + " } public class Tools : B { [Authorize] [LibGate] "
        + "[McpTool(\"l.run\")] public override " + Ret + " }", HostsTools, LibraryGate)]
    [InlineData("public abstract class B { [Wide] public abstract Task Run(); } public class Tools : B { [Authorize] "
        + "[LibGate] [McpTool(\"l.run\")] public override " + Ret + " }", HostsTools, LibraryGate)]
    [InlineData("public interface I { [Wide] Task Run(); } public class Tools : I { [Authorize] [LibGate] "
        + "[McpTool(\"l.run\")] public " + Ret + " }", HostsTools, LibraryGate)]
    [InlineData("public class B { [Wide] public virtual " + Ret + " } [ApiController(\"a\")] public class Api : B { "
        + Verb + "[LibGate] public override " + Ret + " }", "", "")]
    [InlineData("public interface I { [Wide] Task Run(); } [ApiController(\"a\")] public class Api : I { " + Verb
        + "[LibGate] public " + Ret + " }", "", "")]
    public void A_derived_gate_behind_a_served_method_builds_with_the_exact_gate(
        string types, string host, string gates) => Assert.Empty(Reported(Compile(
            Source(host, gates), Image(Library("public sealed class WideAttribute : LibGateAttribute { } " + types,
                OwnDeclaration)))));

    [Theory(DisplayName = "[APIL-199] APILITE063 is quiet for a declaration of a referenced assembly that no served "
        + "call passes through")]
    [InlineData("[LibGate] public class Plain { [Authorize] public " + Ret + " }")]
    [InlineData("public class Tools { " + Tool + " [LibGate] public Task Help() => Task.CompletedTask; }")]
    [InlineData("public class Tools : IAuthorizer { " + Tool + " public Task<bool> HasPermissionAsync(string u, "
        + "string p) => Task.FromResult(true); }")]
    [InlineData("public class Root { [LibGate] public " + Ret + " } public class Tools : Root { [McpTool(\"l.run\")] "
        + "public new " + Ret + " }")]
    public void An_unserved_declaration_is_not_reported(string types) =>
        Assert.Empty(Reported(Compile(Source(HostsTools, LibraryGate), Image(Library(types)))));

    [Theory(DisplayName = "[APIL-199] a project with no [McpToolHost] serves no referenced tool, so APILITE063 is "
        + "quiet about one")]
    [InlineData("[LibGate] public class Tools { " + Tool + " }", "")]
    [InlineData("public class Tools { " + Tool + " }", "[assembly: LibGate] ")]
    public void A_project_without_a_tool_host_reports_no_library_tool(string types, string head) =>
        Assert.Empty(Reported(Compile(Source("", LibraryGate), Image(Library(types, head)))));
}
