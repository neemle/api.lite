using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-20 (Generator, unit stage): the registration the generator writes for what the rows of RegistrationSeamTests
// do not declare: the constructor dependencies of every shape, the actions a missing service is blamed on when there
// are more than three, a permission that audits its denials, and each reason an MCP host is not registered. The text of
// the module and of the host registration is read as written; the type names the module is written with are asked of
// TypeOfName directly.
[Trait("Layer", "Unit")]
public sealed class RegistrationCoverageTests
{
    private const string Controllers = """
        using System;
        using System.Collections.Generic;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        namespace C
        {
            public sealed class Store { }
            [ApiController("many")]
            public sealed class ManyController(
                Store[] arrays, Store[,] grid, int? count, (int, string) pair, dynamic loose, List<Store> list,
                Dictionary<string, List<Store>> nested)
            {
                [Get("one")] public Task One() => Task.CompletedTask;
                [Get("two")] public Task Two() => Task.CompletedTask;
                [Get("three")] public Task Three() => Task.CompletedTask;
                [Get("four")] public Task Four() => Task.CompletedTask;
                [Authorize] [Get("five")] public Task Five() => Task.CompletedTask;
                [RequirePermission("p")] [AuditPermissionDenial("entity", "read")] [Get("six/{tenantId}")]
                public Task Six(Guid tenantId) => Task.CompletedTask;
            }
        }
        """;

    private static string Text(string source, string hint, string? name = null, params string[] properties)
    {
        var values = properties.Select(p => p.Split('=')).ToDictionary(p => "build_property." + p[0], p => p[1]);
        var compilation = name is null
            ? GeneratorCompileHarness.Compile("Reg_" + Guid.NewGuid().ToString("N"), source,
                GeneratorCompileHarness.ShippedReferences())
            : GeneratorCompileHarness.Compiles(CSharpCompilation.Create(
                null, [GeneratorCompileHarness.Parse(source)], GeneratorCompileHarness.ShippedReferences(),
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)));
        var run = GeneratorCompileHarness.Run(compilation, new BuildProperties(values), new RegistrationGenerator());
        Assert.All(run.Result.Results, r => Assert.Null(r.Exception));
        return GeneratorCompileHarness.Flat(run.Text(hint));
    }

    [Fact(DisplayName = "a service is blamed on its first three actions and a count of the rest")]
    public void Sites_are_cut_after_three()
    {
        var text = Text(Controllers, RegistrationGenerator.Hint);

        Assert.Contains("ManyController.One, ManyController.Two, ManyController.Three and 3 more", text);
    }

    [Fact(DisplayName = "every shape of constructor parameter is asked of the container as written: an array, a "
                        + "multidimensional array, a nullable, a tuple, a generic and a type with no shape")]
    public void Every_dependency_is_named_as_written()
    {
        var text = Text(Controllers, RegistrationGenerator.Hint);

        var squeezed = text.Replace(" ", "");

        foreach (var expected in new[]
                 {
                     "typeof(global::C.Store[])", "typeof(global::C.Store[,])", "typeof(global::System.Int32?)",
                     "typeof(global::System.ValueTuple<global::System.Int32,global::System.String>)",
                     "typeof(dynamic)", "typeof(global::System.Collections.Generic.List<global::C.Store>)",
                     "typeof(global::System.Collections.Generic.Dictionary<global::System.String,"
                     + "global::System.Collections.Generic.List<global::C.Store>>)",
                 })
            Assert.Contains(expected, squeezed);
    }

    [Fact(DisplayName = "an action that authenticates, authorizes and audits its denials needs the authenticator, "
                        + "the authorizer, the tenant access and the audit")]
    public void An_audited_permission_needs_the_audit()
    {
        var declarations = TenantDeclarations.Access + TenantDeclarations.DenialAudit;
        var text = Text(
            Controllers.Replace("namespace C\n", declarations + "namespace C\n", StringComparison.Ordinal),
            RegistrationGenerator.Hint);

        foreach (var service in new[] { "IAuthenticator", "IAuthorizer", "ITenantAccess", "IPermissionDenialAudit" })
            Assert.Contains($"typeof(global::Neemle.ApiLite.{service})", text);
        Assert.Contains("ManyController.Five", text);
    }

    [Fact(DisplayName = "a compilation without a name registers its module under App")]
    public void An_unnamed_compilation_is_App() =>
        Assert.Contains("\"App\"", Text(Controllers, RegistrationGenerator.Hint, name: "none"));

    private const string Tools = """
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        public sealed class Tooling { [McpTool("t", Description = "d")] public Task Go() => Task.CompletedTask; }
        """;

    private static string Host(string declaration, string tools = Tools, params string[] properties) =>
        Text("using Neemle.ApiLite;\n" + tools + "\n" + declaration, RegistrationGenerator.McpHint, null, properties);

    [Theory(DisplayName = "a host that is a plain, public, parameterless class of McpHost is registered, in the global "
                          + "namespace or in one, whatever Audit member it declares")]
    [InlineData("[McpToolHost] public partial class Host : McpHost;")]
    [InlineData("namespace Deep.Hosts { [McpToolHost] public partial class Host : McpHost; }")]
    [InlineData("[McpToolHost] public partial class Host : McpHost { public Host() { } }")]
    [InlineData("public class Middle : McpHost { } [McpToolHost] public partial class Host : Middle;")]
    [InlineData("[McpToolHost] public partial class Host : McpHost { public new void Audit(int other) { } }")]
    [InlineData("[McpToolHost] public partial class Host : McpHost { public new void Audit() { } }")]
    public void A_host_is_registered(string declaration)
    {
        var text = Host(declaration);

        Assert.Contains("protected override", text);
        Assert.Contains("RegisterMcpHost", text);
        Assert.Equal(
            declaration.Contains("namespace", StringComparison.Ordinal), text.Contains("namespace Deep.Hosts"));
    }

    [Theory(DisplayName = "a host is not registered when it is nested, generic, not a McpHost, has no public "
                          + "constructor of no parameters, or is not the only host")]
    [InlineData("public class Outer { [McpToolHost] public partial class Host : McpHost; }")]
    [InlineData("[McpToolHost] public partial class Host<T> : McpHost;")]
    [InlineData("[McpToolHost] public partial class Host { }")]
    [InlineData("[McpToolHost] public partial class Host : McpHost { private Host() { } }")]
    [InlineData("[McpToolHost] public partial class Host : McpHost { public Host(int x) { } }")]
    [InlineData(
        "[McpToolHost] public partial class Host : McpHost; [McpToolHost] public partial class Other : McpHost;")]
    public void A_host_is_not_registered(string declaration) => Assert.Equal("", Host(declaration));

    [Fact(DisplayName = "a host with no tool anywhere in the assembly or its references is not registered")]
    public void A_host_with_no_tool_is_not_registered() =>
        Assert.Equal("", Host("[McpToolHost] public partial class Host : McpHost;", "public sealed class Plain { }"));

    [Fact(DisplayName = "a host of a compilation with no name is registered under App")]
    public void A_host_of_an_unnamed_compilation_is_App()
    {
        var compilation = GeneratorCompileHarness.Compiles(CSharpCompilation.Create(
            null, [GeneratorCompileHarness.Parse(
                "using Neemle.ApiLite;\n" + Tools + "\n[McpToolHost] public partial class Host : McpHost;")],
            GeneratorCompileHarness.ShippedReferences(),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)));

        var text = GeneratorCompileHarness.Run(compilation, new RegistrationGenerator())
            .Text(RegistrationGenerator.McpHint);

        Assert.Contains("\"App\"", text);
    }

    [Fact(DisplayName = "a host is not registered when the tool marker is defined twice and so names no type")]
    public void A_twice_defined_marker_finds_no_tool()
    {
        var twin = GeneratorCompileHarness.Compile(
            "Twin", "namespace Neemle.ApiLite { public sealed class McpToolAttribute : System.Attribute { } }",
            GeneratorCompileHarness.PlatformReferences());
        var compilation = GeneratorCompileHarness.Compile(
            "Twice", "using Neemle.ApiLite;\n" + Tools + "\n[McpToolHost] public partial class Host : McpHost;",
            [.. GeneratorCompileHarness.ShippedReferences(), GeneratorCompileHarness.ImageReference(twin)],
            doesNotCompile: new GeneratorCompileHarness.Uncompilable(
                "the tool marker is declared twice", "CS0433 The type 'McpToolAttribute' exists in both"));
        Assert.Null(compilation.GetTypeByMetadataName("Neemle.ApiLite.McpToolAttribute"));

        var run = GeneratorCompileHarness.Run(compilation, new RegistrationGenerator());

        Assert.Equal("", run.Text(RegistrationGenerator.McpHint));
    }

    [Fact(DisplayName = "a host is not registered when the build names another McpToolSpec")]
    public void A_host_of_another_spec_is_not_registered() =>
        Assert.Equal("", Host(
            "[McpToolHost] public partial class Host : McpHost;", Tools, "ApiLiteMcpToolSpec=Other.Spec"));

    [Theory(DisplayName = "a type name is spelt as the C# a generated file holds: keywords as they are, others from "
                          + "the global namespace, a nullable reference type as its type, arrays and generics through")]
    [InlineData("int", "int")]
    [InlineData("string", "string")]
    [InlineData("A.B", "global::A.B")]
    [InlineData("int?", "int?")]
    [InlineData("string?", "string")]
    [InlineData("object?", "object")]
    [InlineData("A.B?", "global::A.B")]
    [InlineData("A.B[]", "global::A.B[]")]
    [InlineData("A.B<int>", "global::A.B<int>")]
    [InlineData("A.B<C.D, int?>", "global::A.B<global::C.D, int?>")]
    [InlineData("A.B<C.D<E, F>, G>", "global::A.B<global::C.D<global::E, global::F>, global::G>")]
    [InlineData(" A.B ", "global::A.B")]
    public void A_type_name_is_spelt_for_generated_code(string name, string expected)
    {
        var field = Cs(RegistrationGenerator.TypeOfName(name));

        Assert.Equal($"public {expected} F;", field);
    }

    private static string Cs(Neemle.CSharpComposer.Model.CsType type) =>
        GeneratorCompileHarness.Flat(Neemle.CSharpComposer.Cs.Document().Class("T").Field(type, "F").Public().End()
            .End().Render()).Split('{')[1].Replace("}", "").Trim();
}
