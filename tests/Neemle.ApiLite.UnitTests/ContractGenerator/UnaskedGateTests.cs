using System.Globalization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class UnaskedGateTests
{
    private const string Id = "APILITE063";

    private const string OnAType = "it is on a type, and a gate is read from a method only; put it on each action or "
        + "tool, or remove it";

    private const string Nobody = "the tool authenticates nobody; add [Authorize], or remove the gate";

    private const string LibraryGate = """
        [assembly: ApiLiteGate(typeof(LibGateAttribute), Model = "tenantId", Method = nameof(MmAccess.TenantOwner))]

        """;

    internal static readonly MetadataReference[] References = GeneratorCompileHarness.PlatformReferencesWith(
        [Path.Combine(AppContext.BaseDirectory, "Neemle.ApiLite.Runtime.dll")]);

    internal static string Source(string classes, string gates = "") =>
        ModelRestHosts.Usings + ModelMcpHosts.Models + gates + ModelMcpHosts.Types + classes;

    internal static CSharpCompilation Compile(string source, params MetadataReference[] also)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "Gates", [GeneratorCompileHarness.Parse(source)], [.. References, .. also]);
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        return compilation;
    }

    internal static Diagnostic[] Reported(CSharpCompilation compilation, BuildProperties? properties = null)
    {
        var run = GeneratorCompileHarness.Run(
            compilation, properties ?? BuildProperties.None, new RegistrationGenerator());
        Assert.DoesNotContain(run.Diagnostics, d => d.Id == "CS8785");
        return [.. run.Diagnostics.Where(d => d.Id == Id)];
    }

    internal static string Message(Diagnostic diagnostic) => diagnostic.GetMessage(CultureInfo.InvariantCulture);

    internal static string Marked(string source, Diagnostic diagnostic) =>
        source.Substring(diagnostic.Location.SourceSpan.Start, diagnostic.Location.SourceSpan.Length);

    [Theory(DisplayName = "[SEC][APIL-199] APILITE063 refuses a declared gate on a type, once for the type that "
        + "carries it")]
    [InlineData("[MmOwner] public class A { }", "A", "MmOwner", "MmOwner")]
    [InlineData("[MmOwner] [ApiController(\"a\")] public class A { }", "A", "MmOwner", "MmOwner")]
    [InlineData("[MmOwner] [ApiController(\"a\", SkipResourceGates = true)] public class A { }", "A", "MmOwner",
        "MmOwner")]
    [InlineData("[MmKeyed(\"k\")] public class A { }", "A", "MmKeyed", "MmKeyed(\"k\")")]
    [InlineData("[MmOwner] public record A { }", "A", "MmOwner", "MmOwner")]
    [InlineData("[MmOwner] public struct A { }", "A", "MmOwner", "MmOwner")]
    [InlineData("[MmOwner] public record struct A { }", "A", "MmOwner", "MmOwner")]
    [InlineData("[MmOwner] public interface IA { }", "IA", "MmOwner", "MmOwner")]
    [InlineData("public class O { [MmOwner] private class A { } }", "O.A", "MmOwner", "MmOwner")]
    [InlineData("[MmOwner] public partial class A { } public partial class A { }", "A", "MmOwner", "MmOwner")]
    [InlineData("[MmOwner] public class B { } public class A : B { } public class C : B { }", "B", "MmOwner",
        "MmOwner")]
    [InlineData("[MmOwner] public class B<T> { } public class A : B<int> { } public class C : B<string> { }",
        "B<T>", "MmOwner", "MmOwner")]
    public void A_gate_on_a_type_is_reported(string classes, string carrier, string gate, string marked)
    {
        var source = Source(classes);

        var diagnostic = Assert.Single(Reported(Compile(source)));

        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal($"{carrier}: the gate attribute [{gate}] is never asked: {OnAType}", Message(diagnostic));
        Assert.Equal(marked, Marked(source, diagnostic));
    }

    [Fact(DisplayName = "[SEC][APIL-199] APILITE063 reads the base classes of a referenced assembly, to the last one")]
    public void A_gate_on_a_referenced_base_is_reported()
    {
        var library = GeneratorCompileHarness.Compile("Bases", """
            public sealed class LibGateAttribute : System.Attribute { }

            [LibGate]
            public class LibRoot { }

            public class LibMiddle : LibRoot { }
            """, References);
        using var image = new MemoryStream();
        Assert.True(library.Emit(image).Success);

        var diagnostic = Assert.Single(Reported(Compile(
            Source("public class A : LibMiddle { } public class C : LibRoot { }", LibraryGate),
            MetadataReference.CreateFromImage(image.ToArray()))));

        Assert.Equal(
            $"LibRoot (assembly {library.AssemblyName}): the gate attribute [LibGate] is never asked: {OnAType}",
            Message(diagnostic));
        Assert.Equal(Location.None, diagnostic.Location);
    }

    [Theory(DisplayName = "[APIL-199] an attribute no ApiLiteGate declares, a declared gate on a method and an enum "
        + "or delegate are not reported by APILITE063")]
    [InlineData("public sealed class MarkAttribute : Attribute { } [Mark] public class A { }")]
    [InlineData("[Authorize] public class A { [MmOwner] public Task Run() => Task.CompletedTask; }")]
    [InlineData("[MmOwner] public enum A { One }")]
    [InlineData("[MmOwner] public delegate void A();")]
    public void Another_place_is_not_reported(string classes) => Assert.Empty(Reported(Compile(Source(classes))));

    [Fact(DisplayName = "[APIL-199] APILITE063 is not reported under the pre-compile stand-down")]
    public void A_stood_down_build_reports_nothing()
    {
        var compilation = Compile(Source("[MmOwner] public class A { }"));
        var stoodDown = new BuildProperties(
            new Dictionary<string, string>(StringComparer.Ordinal) { ["build_property.ApiLitePreCompile"] = "true" });

        Assert.Single(Reported(compilation));
        Assert.Empty(Reported(compilation, stoodDown));
    }

    [Fact(DisplayName = "[SEC][APIL-199] APILITE063 is reported by the pre-compile runner and fails it")]
    public void The_pre_compile_runner_reports_it()
    {
        var work = Path.Combine(Path.GetTempPath(), "apilite-gate-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            File.WriteAllText(Path.Combine(work, "S.cs"), Source("[MmOwner] public class A { }"));
            File.WriteAllText(Path.Combine(work, "sources.txt"), Path.Combine(work, "S.cs"));
            File.WriteAllLines(Path.Combine(work, "refs.txt"), References.Select(r => r.Display!));
            using var output = new StringWriter();

            var exit = Neemle.ApiLite.Runner.Runner.Execute(
                [Path.Combine(work, "out"), Path.Combine(work, "sources.txt"), Path.Combine(work, "refs.txt")],
                Neemle.ApiLite.Runner.Runner.DefaultGenerators(), output);

            Assert.NotEqual(0, exit);
            Assert.Contains(Id, output.ToString(), StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(work, true);
        }
    }

    private const string Gated = """
        {CLASS}public class Open
        {
            {METHOD}[{GATE}]
            [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
            [McpTool("g.open", Description = "d", Mask = "Masked", {TOOL})]
            public Task<Outcome<Thing>> Gated(Guid tenantId) => Act.Run();

            [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
            [McpTool("g.free", Description = "d", Mask = "Masked", {TOOL})]
            public Task<Outcome<Thing>> Free(Guid tenantId) => Act.Run();
        }
        """;

    private static ModelMcpRun.Built Tools(string gate, string onClass = "", string onMethod = "") =>
        ModelMcpRun.Compile(ModelMcpHosts.Source(Gated
            .Replace("{CLASS}", onClass, StringComparison.Ordinal)
            .Replace("{METHOD}", onMethod, StringComparison.Ordinal)
            .Replace("{GATE}", gate, StringComparison.Ordinal)
            .Replace("{TOOL}", ModelMcpRun.Tool, StringComparison.Ordinal)));

    private static string Emitted(string tool) => McpToolGenerator.MethodName(tool) + "(";

    [Theory(DisplayName = "[SEC][APIL-199] APILITE063 refuses a tool that authenticates nobody and carries a declared "
        + "gate, and keeps the tool without one")]
    [InlineData("MmOwner", "MmOwner")]
    [InlineData("MmKeyed(\"k\")", "MmKeyed")]
    public void A_gate_on_a_public_tool_is_refused(string gate, string named)
    {
        var built = Tools(gate);

        Assert.Equal([Id], ModelMcpRun.Ids(built));
        Assert.Equal(
            $"Mm.Open.Gated ([McpTool(\"g.open\")]): the gate attribute [{named}] is never asked: {Nobody}",
            ModelMcpRun.Message(built, Id));
        Assert.Equal(DiagnosticSeverity.Error, ModelMcpRun.Only(built, Id).Severity);
        Assert.DoesNotContain(Emitted("g.open"), built.Tools, StringComparison.Ordinal);
        Assert.Contains(Emitted("g.free"), built.Tools, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "[SEC][APIL-199] a gated tool that authenticates by [Authorize] is asked its gate and is "
        + "not reported")]
    [InlineData("[Authorize] ", "")]
    [InlineData("", "[Authorize] ")]
    public void A_gate_on_an_authenticated_tool_is_asked(string onClass, string onMethod)
    {
        var built = Tools("MmOwner", onClass, onMethod);

        Assert.Empty(ModelMcpRun.Ids(built));
        Assert.Contains("TenantOwner", ModelMcpRun.Wrapper(built, "g.open"), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][APIL-199] APILITE063 refuses a declared gate on the class of a tool")]
    public void A_gate_on_a_tool_class_is_reported()
    {
        var built = ModelMcpRun.Compile(ModelMcpHosts.Source("""
            [MmOwner]
            [Authorize]
            public class OnClass
            {
                [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
                [McpTool("g.class", Description = "d", Mask = "Masked", {TOOL})]
                public Task<Outcome<Thing>> Run(Guid tenantId) => Act.Run();
            }
            """.Replace("{TOOL}", ModelMcpRun.Tool, StringComparison.Ordinal)));

        Assert.Equal($"Mm.OnClass: the gate attribute [MmOwner] is never asked: {OnAType}",
            ModelMcpRun.Message(built, Id));
    }
}
