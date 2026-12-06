using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-20 (Generator, unit stage): the two helpers every read stage and every output of the generators goes through.
// ReadDeclared is where a node without a symbol in the compilation (the compilation moved on) becomes "nothing" for
// every read stage at once; RegisterApiLiteOutput refuses to run its action while the generators stand down, whether
// or not the source it was handed is itself gated.
[Trait("Layer", "Unit")]
public sealed class StandDownDeclaredTests
{
    private const string Source = "public class C { public void M(int p) { } }";

    private static CSharpCompilation Compile(string name) =>
        GeneratorCompileHarness.Compile(name, Source, GeneratorCompileHarness.PlatformReferences());

    private static ClassDeclarationSyntax ClassOf(Compilation compilation) =>
        compilation.SyntaxTrees.Single().GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>().Single();

    [Fact(DisplayName = "a node of the compilation is read through its declared symbol")]
    public void A_node_of_the_compilation_is_read()
    {
        var compilation = Compile("Here");

        Assert.Equal("C", compilation.ReadDeclared<INamedTypeSymbol, string>(
            ClassOf(compilation), default, symbol => symbol.Name));
    }

    [Fact(DisplayName = "a node whose tree is not in the compilation reads as nothing, and read is never called")]
    public void A_node_of_another_compilation_reads_as_nothing()
    {
        var node = ClassOf(Compile("Before"));
        var called = false;

        var read = Compile("After").ReadDeclared<INamedTypeSymbol, string>(node, default, symbol =>
        {
            called = true;
            return symbol.Name;
        });

        Assert.Null(read);
        Assert.False(called);
    }

    [Fact(DisplayName = "a node whose declared symbol is not of the kind asked for reads as nothing")]
    public void A_symbol_of_another_kind_reads_as_nothing()
    {
        var compilation = Compile("Kind");

        Assert.Null(compilation.ReadDeclared<IMethodSymbol, string>(ClassOf(compilation), default, _ => "read"));
        Assert.Null(compilation.DeclaredSymbol<IMethodSymbol>(ClassOf(compilation), default));
        Assert.NotNull(compilation.DeclaredSymbol<INamedTypeSymbol>(ClassOf(compilation), default));
    }

    private sealed class Probe(Action<string> seen) : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            var names = context.SyntaxProvider.CreateSyntaxProvider(
                static (n, _) => n is ClassDeclarationSyntax,
                static (c, _) => ((ClassDeclarationSyntax)c.Node).Identifier.Text);
            context.RegisterApiLiteOutput(names, (_, name) => seen("each " + name));
            context.RegisterApiLiteOutput(names.Collect(), (_, all) => seen("all " + string.Join(",", all)));
        }
    }

    [Theory(DisplayName = "an output registered over a source that is not gated runs its action unless the "
                          + "generators stand down, for one value and for many")]
    [InlineData(false, "each C|all C")]
    [InlineData(true, "")]
    public void An_output_is_gated_by_the_flag(bool standDown, string expected)
    {
        var seen = new List<string>();
        var properties = new BuildProperties(new Dictionary<string, string>
        {
            ["build_property.ApiLitePreCompile"] = standDown ? "true" : "false",
        });

        GeneratorCompileHarness.Run(Compile("Gate"), properties, new Probe(seen.Add));

        Assert.Equal(expected, string.Join("|", seen.Order(StringComparer.Ordinal).Reverse()));
    }
}
