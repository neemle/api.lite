using System.Globalization;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.ServedLibraryTests;
using static Neemle.ApiLite.Tests.UnaskedGateTests;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class GateArgumentTests
{
    private const string Id = "APILITE065";

    private const string Extra = """
        [assembly: ApiLiteGate(typeof(NeedsRoleAttribute), Model = "tenantId", Method = nameof(MmAccess.TenantOwner))]
        [assembly: ApiLiteGate(typeof(LevelAttribute), Model = "tenantId", Method = nameof(MmAccess.TenantOwner))]
        [assembly: ApiLiteGate(typeof(PairAttribute), Model = "tenantId", Method = nameof(MmAccess.TenantOwner))]
        [assembly: ApiLiteGate(typeof(TaggedAttribute), Model = "tenantId", Method = nameof(MmAccess.TenantKeyed))]

        """;

    private const string Attributes = """
        public sealed class NeedsRoleAttribute : Attribute { public string Role { get; set; } = ""; }

        public sealed class LevelAttribute(int level) : Attribute { public int Level { get; } = level; }

        public sealed class PairAttribute(string a, string b) : Attribute { public string Both { get; } = a + b; }

        public sealed class TaggedAttribute : Attribute
        {
            public TaggedAttribute() { }
            public TaggedAttribute(string key) => Key = key;
            public string Key { get; } = "";
            public int Extra { get; set; }
        }

        """;

    private const string Ret = "Task Run(Guid tenantId) => Task.CompletedTask;";

    private static string Tool(string gate) =>
        "public class A { [Authorize] [McpTool(\"g.t\")] " + gate + " public " + Ret + " }";

    private static string Action(string gate) =>
        "[ApiController(\"a\")] public class A { [Authorize] [Get(\"{tenantId}/x\")] " + gate + " public " + Ret
        + " }";

    private static Diagnostic[] Of(Compilation compilation, string id, BuildProperties? properties = null)
    {
        var run = GeneratorCompileHarness.Run(
            (Microsoft.CodeAnalysis.CSharp.CSharpCompilation)compilation, properties ?? BuildProperties.None,
            new RegistrationGenerator(), new ApiGenerator());
        Assert.DoesNotContain(run.Diagnostics, d => d.Id == "CS8785");
        return [.. run.Diagnostics.Where(d => d.Id == id)];
    }

    private static string Message(Diagnostic diagnostic) => diagnostic.GetMessage(CultureInfo.InvariantCulture);

    private static string Dropped(string carrier, string gate) =>
        $"{carrier}: an argument of [{gate}] never reaches the gate method: a gate passes one string constructor "
        + "argument and nothing else";

    [Theory(DisplayName = "[SEC][APIL-199] APILITE065 refuses a gate argument that the generated call leaves out, on "
        + "a tool and on an action")]
    [InlineData("[NeedsRole(Role = \"admin\")]", "NeedsRole")]
    [InlineData("[Level(3)]", "Level")]
    [InlineData("[Pair(\"a\", \"b\")]", "Pair")]
    [InlineData("[Tagged(\"k\", Extra = 1)]", "Tagged")]
    public void A_dropped_argument_is_refused(string written, string gate)
    {
        foreach (var classes in new[] { Tool(written), Action(written) })
        {
            var source = Source(Attributes + classes, Extra);

            var diagnostic = Assert.Single(Of(Compile(source), Id));

            Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
            Assert.Equal(Dropped("A.Run", gate), Message(diagnostic));
            Assert.Equal(written[1..^1], Marked(source, diagnostic));
        }
    }

    [Theory(DisplayName = "[APIL-199] APILITE065 is quiet for a gate with no argument or with one string")]
    [InlineData("[NeedsRole]")]
    [InlineData("[Tagged(\"k\")]")]
    [InlineData("[MmOwner]")]
    [InlineData("[MmKeyed(\"k\")]")]
    [InlineData("[MmKeyed(null!)]")]
    [InlineData("[Tagged]")]
    public void A_passed_argument_is_not_reported(string written)
    {
        Assert.Empty(Of(Compile(Source(Attributes + Tool(written), Extra)), Id));
        Assert.Empty(Of(Compile(Source(Attributes + Action(written), Extra)), Id));
    }

    [Fact(DisplayName = "[SEC][APIL-199] APILITE065 refuses a dropped argument on a referenced tool that the host "
        + "generates, and leaves a referenced action to its own build")]
    public void A_dropped_argument_in_a_library_is_refused_for_a_tool()
    {
        const string level = "public sealed class LevelAttribute(int level) : System.Attribute "
            + "{ public int Level { get; } = level; } ";
        const string gates = """
            [assembly: ApiLiteGate(typeof(LevelAttribute), Model = "tenantId", Method = nameof(MmAccess.TenantOwner))]

            """;
        var tool = Image(Library(level + "public class Tools { [Authorize] [McpTool(\"l.run\")] [Level(3)] public "
            + Ret + " }"));
        var action = Image(Library(level + "[ApiController(\"a\")] public class Api { [Authorize] [Get(\"x\")] "
            + "[Level(3)] public " + Ret + " }"));

        var diagnostic = Assert.Single(Of(Compile(Source(HostsTools, gates), tool), Id));

        Assert.Equal(
            Dropped("Tools.Run (assembly Lib)", "Level") + "; fix that assembly or remove the reference",
            Message(diagnostic));
        Assert.Equal(Location.None, diagnostic.Location);
        Assert.Empty(Of(Compile(Source(HostsTools, gates), action), Id));
    }

    [Theory(DisplayName = "[SEC][APIL-199] APILITE056 refuses a generic gate attribute class, whose type arguments the "
        + "gate method never sees")]
    [InlineData("public sealed class CheckAttribute<T> : Attribute { }", "CheckAttribute<Owner>",
        "CheckAttribute`1")]
    [InlineData("public sealed class Outer<T> { public sealed class InnerAttribute : Attribute { } }",
        "Outer<Owner>.InnerAttribute", "Outer`1+InnerAttribute")]
    public void A_generic_gate_attribute_is_refused(string attribute, string named, string name)
    {
        var gates = "[assembly: ApiLiteGate(typeof(" + named + "), Model = \"tenantId\", "
            + "Method = nameof(MmAccess.TenantOwner))]\n";

        var diagnostic = Assert.Single(
            Of(Compile(Source("public sealed class Owner; " + attribute, gates)), "APILITE056"));

        Assert.Equal(
            $"The attribute of gate '{name}': a gate attribute class is not generic, its type arguments never reach "
            + $"the gate method; the declaration of gate '{name}' is dropped, so no gate is emitted from it",
            Message(diagnostic));
    }

    [Fact(DisplayName = "[SEC][APIL-199] the pre-compile runner reports the swept gate, the dropped argument and the "
        + "undeclared library model, and a stood-down build reports none")]
    public void The_runner_reports_the_new_checks()
    {
        var work = Path.Combine(Path.GetTempPath(), "apilite-swept-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            var library = Library("[ApiController(\"a\")] public class Api { [Get(\"{tenantId}/x\")] public " + Ret
                + " }");
            Assert.True(ServedLibraryTests.WithEndpoints(library).Emit(Path.Combine(work, "Lib.dll")).Success);
            var classes = Attributes + Tool("[Level(3)]") + " public class B { [MmOwner] public B() { } }";
            var source = Source(classes, Extra);
            File.WriteAllText(Path.Combine(work, "S.cs"), source);
            File.WriteAllText(Path.Combine(work, "sources.txt"), Path.Combine(work, "S.cs"));
            File.WriteAllLines(
                Path.Combine(work, "refs.txt"),
                References.Select(r => r.Display!).Append(Path.Combine(work, "Lib.dll")));
            using var output = new StringWriter();

            var exit = Neemle.ApiLite.Runner.Runner.Execute(
                [Path.Combine(work, "out"), Path.Combine(work, "sources.txt"), Path.Combine(work, "refs.txt")],
                Neemle.ApiLite.Runner.Runner.DefaultGenerators(), output);

            Assert.NotEqual(0, exit);
            foreach (var id in new[] { "APILITE063", "APILITE064", "APILITE065" })
                Assert.Contains(id, output.ToString(), StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(work, true);
        }
    }

    [Fact(DisplayName = "[APIL-199] a stood-down build reports no dropped gate argument")]
    public void A_stood_down_build_reports_no_argument()
    {
        var compilation = Compile(Source(Attributes + Tool("[Level(3)]"), Extra));
        var stoodDown = new BuildProperties(
            new Dictionary<string, string>(StringComparer.Ordinal) { ["build_property.ApiLitePreCompile"] = "true" });

        Assert.Single(Of(compilation, Id));
        Assert.Empty(Of(compilation, Id, stoodDown));
    }
}
