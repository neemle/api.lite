using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.AccessRows;
using static Neemle.ApiLite.Tests.ServedLibraryTests;
using static Neemle.ApiLite.Tests.UnaskedGateTests;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class DeclaredElsewhereTests
{
    private const string Sec = """
        [assembly: ApiLiteGate(typeof(LibGateAttribute), Model = "tenantId", Method = "IsOwner")]

        public class LibGateAttribute : Attribute { }
        """;

    private const string Action = Controller + "public class A { " + Route + "[LibGate] public " + ById + " }";

    private const string Served = "public class A { [Authorize] " + Tool + "[LibGate] public " + ById + " }";

    private static MetadataReference Security() => Named("Sec", Sec);

    private static string Beside(string classes) => classes.StartsWith(HostsTools, StringComparison.Ordinal)
        ? " and give the tool an [McpAccess] that asks about 'tenantId' (replacing an Unscoped one)"
        : "";

    [Theory(DisplayName = "[SEC][APIL-199] APILITE063 refuses a gate only a referenced library declares on the "
        + "project's own served method, at the attribute")]
    [InlineData(Action)]
    [InlineData(HostsTools + Served)]
    public void A_library_only_gate_on_an_own_method_is_refused(string classes)
    {
        foreach (var source in new[] { Source(classes), ModelRestHosts.Usings + classes })
        {
            var diagnostic = Assert.Single(Reported(Compile(source, Security())));

            Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
            Assert.Equal(Gate("A.Run", "LibGate", DeclareHere("Sec") + Beside(classes)), Message(diagnostic));
            Assert.Equal("LibGate", Marked(source, diagnostic));
        }
    }

    [Fact(DisplayName = "[SEC][APIL-199] APILITE063 refuses a class derived from a gate only a library declares")]
    public void A_derived_class_of_a_library_only_gate_is_refused()
    {
        var reported = Messages(
            Plain("public class MineAttribute : LibGateAttribute { } " + Controller + "public class A { " + Route
                + "[Mine] public " + ById + " }", Security()), "APILITE063");

        Assert.Equal(
            [
                Gate("A.Run", "Mine", "it derives from the gate attribute [LibGate], and a gate is matched by its "
                    + "exact class; declare it with [assembly: ApiLiteGate] or apply [LibGate]"),
            ], reported);
    }

    [Theory(DisplayName = "[SEC][APIL-199] APILITE063 refuses a library-only gate behind a served method and on its "
        + "type")]
    [InlineData(
        "public class B { [LibGate] public virtual " + ById + " } " + Controller + "public class A : B { " + Route
        + "public override " + ById + " }", "A.Run")]
    [InlineData("[LibGate] " + Controller + "public class A { " + Route + "public " + ById + " }", "A")]
    public void A_library_only_gate_around_an_own_method_is_refused(string classes, string carrier)
    {
        var reported = Messages(Plain(classes, Security()), "APILITE063");

        var message = Assert.Single(reported);
        Assert.StartsWith($"{carrier}: the gate attribute [LibGate] is never asked: ", message,
            StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[APIL-199] a library that declares and uses its gate on its own controller reports nothing "
        + "to a host that adds nothing")]
    public void A_library_that_asks_its_own_gate_is_not_reported()
    {
        var library = Named("Lib", Sec + "\n" + Controller + "public class Api { " + Route + "[LibGate] public "
            + ById + " }");

        Assert.Empty(Messages(Plain("", library), "APILITE063"));
    }

    [Fact(DisplayName = "[APIL-199] a tool library without a host leaves a shared gate to the host that serves it")]
    public void A_tool_library_without_a_host_leaves_the_gate_to_the_host()
    {
        var security = Security();
        const string tools = "public class Tools { [Authorize] " + Tool + "[LibGate] public " + Ret + " }";

        Assert.Empty(Messages(Plain(tools, security), "APILITE063"));

        var library = Named("Tooling", tools, security);
        Assert.Empty(Messages(Compile(Source(HostsTools, LibraryGate.Replace(
            "nameof(MmAccess.TenantOwner)", "\"TenantOwner\"", StringComparison.Ordinal)), security, library),
            "APILITE063"));
    }

    private const string Model = """
        [assembly: ApiLiteModel("tenantId", typeof(Guid), typeof(object))]

        public sealed class Marker { }
        """;

    private const string Here = "declare the model here with [assembly: ApiLiteModel]";

    private const string Silent = " but this project, which generates the call, does not, so its caller is never "
        + "asked about that model; ";

    private static string Rest(string carrier) =>
        $"{carrier}: route '/api/v1/a/{{tenantId}}/x' names 'tenantId', a model assembly Decl declares" + Silent + Here
        + ", or, if 'tenantId' is not that model, rename the route parameter and the action parameter bound from it, "
        + "or set SkipResourceGates";

    private static string Unasked(string carrier, string parameter) =>
        $"{carrier}: parameter '{parameter}' names 'tenantId', a model assembly Decl declares," + Silent;

    private static string Mcp(string carrier, string parameter) =>
        Unasked(carrier, parameter) + Here + " and give the tool " + (parameter.Split('.').Length > 2
            ? "an [McpAccess]"
            : "[McpAccess(McpAccessClass.Bound, Model = \"tenantId\", Arg = \"tenantId\")]")
        + " and [Authorize], or mark the tool [McpAccess(McpAccessClass.Unscoped, Reason = ...)]";

    [Fact(DisplayName = "[SEC][APIL-199] APILITE064 refuses an own route that names a model only a reference "
        + "declares")]
    public void An_own_route_of_a_library_model_is_refused() =>
        Assert.Equal(
            [Rest("A.Run")],
            Messages(Plain(Controller + "public class A { " + Route + "public " + ById + " }", Named("Decl", Model)),
                "APILITE064"));

    [Theory(DisplayName = "[SEC][APIL-199] APILITE064 refuses an own tool with an argument that names a model only a "
        + "reference declares")]
    [InlineData("public class A { " + Tool + "public " + ById + " }", "tenantId")]
    [InlineData("public sealed record Body(Guid TenantId); public class A { " + Tool
        + "public Task Run(Body body) => Task.CompletedTask; }", "body.TenantId")]
    [InlineData("public sealed record Line(Guid TenantId); public sealed record Body(IReadOnlyList<Line> Lines); "
        + "public class A { " + Tool + "public Task Run(Body body) => Task.CompletedTask; }", "body.Lines.TenantId")]
    [InlineData("public class A { [McpTool(\"g.t\", Arguments = [\"id = tenantId\"])] public Task Run(Guid id) => "
        + "Task.CompletedTask; }", "tenantId")]
    [InlineData("public record struct Body(Guid TenantId); public class A { " + Tool
        + "public Task Run(Body? body) => Task.CompletedTask; }", "body.TenantId")]
    [InlineData("public class A { " + Tool + "public Task Run(Systems.Body body) => Task.CompletedTask; } namespace "
        + "Systems { public sealed record Body(Guid TenantId); }", "body.TenantId")]
    [InlineData("public class A { [McpTool(\"g.t\", Arguments = null)] public " + ById + " }", "tenantId")]
    public void An_own_tool_of_a_library_model_is_refused(string classes, string parameter) =>
        Assert.Equal(
            [Mcp("A.Run", parameter)],
            Messages(Plain(HostsTools + classes, Named("Decl", Model)), "APILITE064"));

    [Fact(DisplayName = "[SEC][APIL-199] APILITE064 refuses a referenced tool that names a model only another "
        + "reference declares")]
    public void A_referenced_tool_of_a_library_model_is_refused()
    {
        var library = Named("Lib", "public class Tools { " + Tool + "public " + ById + " }");

        Assert.Equal(
            [
                Unasked("Tools.Run (assembly Lib)", "tenantId") + "Lib must mark the tool [McpAccess("
                + "McpAccessClass.Unscoped, Reason = ...)], or add [Authorize] and an [McpAccess] (Bound to "
                + "'tenantId' to have it asked) and this project declare the model with [assembly: ApiLiteModel], or "
                + "remove the reference to Lib",
            ],
            Messages(Plain(HostsTools, library, Named("Decl", Model)), "APILITE064"));
    }

    [Fact(DisplayName = "[SEC][APIL-199] APILITE064 refuses a referenced route that names a model only another "
        + "reference declares")]
    public void A_referenced_route_of_a_library_model_is_refused()
    {
        var library = Named("Lib", Controller + "public class Api { " + Route + "public " + ById + " }");

        Assert.Equal(
            [
                "Api.Run (assembly Lib): route '/api/v1/a/{tenantId}/x' names 'tenantId', a model assembly Decl "
                + "declares, but assembly Lib generates the endpoint without it, so its caller is never asked about "
                + "that model; declare the model in Lib with [assembly: ApiLiteModel], or remove the reference to "
                + "Lib",
            ],
            Messages(Plain("", library, Named("Decl", Model)), "APILITE064"));
    }

    [Theory(DisplayName = "[APIL-199] APILITE064 is quiet for a model that is declared here, skipped, unscoped or not "
        + "named")]
    [InlineData("[assembly: ApiLiteModel(\"TenantId\", typeof(Guid), typeof(object))] " + Controller
        + "public class A { " + Route + "public " + ById + " }")]
    [InlineData("[ApiController(\"a\", SkipResourceGates = true)] public class A { " + Route + "public " + ById
        + " }")]
    [InlineData(HostsTools + "public class A { [McpAccess(McpAccessClass.Unscoped, Reason = \"r\")] " + Tool
        + "public " + ById + " }")]
    [InlineData(HostsTools + "public class A { " + Tool + "public Task Run(Guid otherId) => Task.CompletedTask; }")]
    [InlineData(HostsTools + "public class A { " + Tool + "public Task Run([CurrentUser] Guid tenantId) => "
        + "Task.CompletedTask; }")]
    [InlineData("public class A { " + Tool + "public " + ById + " }")]
    [InlineData(HostsTools + "public class A { [McpTool(\"g.t\", Description = \"d\")] public Task Run(string[] ids) "
        + "=> Task.CompletedTask; }")]
    public void A_model_that_is_honoured_or_not_named_is_not_reported(string classes) =>
        Assert.Empty(Messages(Plain(classes, Named("Decl", Model)), "APILITE064"));

    private const string Drops = """
        public sealed class GenericGateAttribute<T> : Attribute { }

        public sealed class BrokenAttribute : Attribute { }

        """;

    private static string Declaration(string gate, string model = "tenantId", string method = "TenantOwner") =>
        $"[assembly: ApiLiteGate(typeof({gate}), Model = \"{model}\", Method = \"{method}\")] ";

    [Theory(DisplayName = "[APIL-199] a gate declaration that is dropped with its own error adds no APILITE063")]
    [InlineData("BrokenAttribute", "tenantId", "TenantOwner", true, "Broken")]
    [InlineData("BrokenAttribute", "noSuchId", "TenantOwner", false, "Broken")]
    [InlineData("BrokenAttribute", "tenantId", "NoSuchMethod", false, "Broken")]
    [InlineData("GenericGateAttribute<int>", "tenantId", "TenantOwner", false, "GenericGate<int>")]
    public void A_dropped_gate_reports_only_its_own_error(
        string gate, string model, string method, bool twice, string written)
    {
        var declarations = Declaration(gate, model, method) + (twice ? Declaration(gate, model, method) : "");
        var classes = Drops + Controller + "public class A { " + Route + $"[{written}] public " + ById + " }";
        var compilation = Compile(ModelRestHosts.Usings + ModelMcpHosts.Models + declarations + ModelMcpHosts.Types
            + classes);

        var run = GeneratorCompileHarness.Run(compilation, new ApiGenerator(), new RegistrationGenerator());

        var error = Assert.Single(run.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.NotEqual("APILITE063", error.Id);
    }

    [Fact(DisplayName = "[APIL-199] a broken declaration here of a gate a library also declares adds no APILITE063")]
    public void A_dropped_declaration_of_a_shared_gate_reports_only_its_own_error()
    {
        var source = ModelRestHosts.Usings + ModelMcpHosts.Models + Declaration("LibGateAttribute", "noSuchId")
            + ModelMcpHosts.Types + Action;

        var run = GeneratorCompileHarness.Run(
            Compile(source, Security()), new ApiGenerator(), new RegistrationGenerator());

        var error = Assert.Single(run.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.NotEqual("APILITE063", error.Id);
    }

    [Fact(DisplayName = "[SEC][APIL-199] APILITE063 reads an override two assemblies above the served tool")]
    public void An_override_two_assemblies_above_is_read()
    {
        var first = Named("First", "public class Tools { " + Tool + "public virtual " + Ret + " }");
        var second = Named("Second", "public class Middle : Tools { }", first);
        var third = Named(
            "Third", "public class LibGateAttribute : Attribute { } public class Leaf : Middle { [LibGate] public "
            + "override " + Ret + " }", first, second);
        const string declaration = """
            [assembly: ApiLiteGate(typeof(LibGateAttribute), Model = "tenantId", Method = "TenantOwner")]

            """;

        var reported = Messages(Compile(Source(HostsTools, declaration), first, second, third), "APILITE063");

        Assert.Equal([Gate("Leaf.Run (assembly Third)", "LibGate", SweptAccessTests.NotServed + Reference)], reported);
    }
}
