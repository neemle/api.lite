using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Neemle.ApiLite.Tests;

// THROWAWAY (APIL-221): the shape Roslyn gives a generator for each [ApiParam] argument it cannot read. Prints only.
public sealed class QaPeerKindsTests
{
    private const string Source = """
        #nullable enable
        using System;
        using Neemle.ApiLite;

        namespace Wire
        {
            public static class Own
            {
                public const string Text = PeerTexts.A;
                public const int Number = PeerTexts.N;
            }

            public sealed class Things
            {
                public void Read(/*parameter*/ string kind) { }
            }
        }
        """;

    private static readonly string[] Cases =
    [
        "[ApiParam(PeerTexts.A)]",
        "[ApiParam(PeerTexts.A, MinLength = 1)]",
        "[ApiParam(\"d\" + PeerTexts.A, MinLength = 1)]",
        "[ApiParam(description: PeerTexts.A)]",
        "[ApiParam($\"x{PeerTexts.A}\")]",
        "[ApiParam(Own.Text, MinLength = 1)]",
        "[ApiParam(\"k\", Values = new string[] { PeerTexts.A })]",
        "[ApiParam(\"k\", Values = new string[] { \"b\", PeerTexts.A })]",
        "[ApiParam(\"k\", Values = new string[] { Own.Text })]",
        "[ApiParam(\"k\", Values = new[] { Own.Text })]",
        "[ApiParam(\"k\", Values = new string[] { \"b\", null! })]",
        "[ApiParam(\"k\", Values = PeerTexts.A)]",
        "[ApiParam(\"k\", MinLength = PeerTexts.N)]",
        "[ApiParam(\"k\", MaxLength = PeerTexts.N)]",
        "[ApiParam(\"k\", MaxLength = PeerTexts.N + 1)]",
        "[ApiParam(\"k\", MaxLength = (int)PeerTexts.L)]",
        "[ApiParam(\"k\", MaxLength = Own.Number)]",
        "[ApiParam(\"k\", MaxLength = PeerTexts.N, MinLength = 1)]",
        "[ApiParam(\"k\", Minimum = PeerTexts.N)]",
        "[ApiParam(\"k\", Maximum = PeerTexts.D)]",
        "[ApiParam(\"k\", Maximum = (double)PeerTexts.N)]",
        "[ApiParam(\"k\", Format = PeerTexts.A)]",
        "[ApiParam(\"k\", Format = Own.Text)]",
        "[ApiParam(\"k\", Single = PeerTexts.B)]",
        "[ApiParam(\"k\", Single = !PeerTexts.B)]",
        "[ApiParam(\"k\", ValuesFrom = typeof(PeerKind))]",
        "[ApiParam(\"k\", NumbersFrom = typeof(PeerLimits))]",
        "[ApiParam(\"k\", ValuesFrom = typeof(PeerKind[]))]",
    ];

    [Fact]
    public void Say()
    {
        foreach (var declared in Cases)
        {
            var compilation = GeneratorCompileHarness.Compile(
                "Kinds", Source.Replace("/*parameter*/", declared), McpGoldenReferences.All());
            var tree = compilation.SyntaxTrees.Single();
            var method = tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Single();
            var model = compilation.GetSemanticModel(tree);
            var attribute = model.GetDeclaredSymbol(method.ParameterList.Parameters[0])!.GetAttributes().Single();
            var written = method.DescendantNodes().OfType<AttributeSyntax>().Single().ArgumentList!.Arguments;
            var ctor = string.Join(",", attribute.ConstructorArguments.Select(Shape));
            var named = string.Join(",", attribute.NamedArguments.Select(x => x.Key + "=" + Shape(x.Value)));
            var syntax = string.Join(",", written.Select(x =>
                (model.GetConstantValue(x.Expression).HasValue ? "const:" : "not-const:")
                + model.GetTypeInfo(x.Expression).Type?.TypeKind));
            Console.WriteLine($"QAKINDS {declared} || ctor=[{ctor}] named=[{named}] syntax=[{syntax}]");
        }
    }

    private static string Shape(TypedConstant value) => value.Kind == TypedConstantKind.Array
        ? "Array(" + (value.IsNull ? "null" : string.Join(";", value.Values.Select(Shape))) + ")"
        : value.Kind + ":" + (value.Value ?? "null")
            + (value.Value is ITypeSymbol type ? "(" + type.TypeKind + ")" : "");

    private const string Peer = """
        namespace Wire
        {
            public static class PeerTexts
            {
                public const string A = "a"; public const int N = 3; public const double D = 3;
            }
            public enum PeerKind { One }
            public static class PeerChecks { public static bool M(string value) => true; }
        }
        """;

    private static readonly string[] Others =
    [
        "[property: Required(ErrorMessage = PeerTexts.A)] string Tag",
        "[property: Required(Code = PeerTexts.A)] string Tag",
        "[property: MaxLength(PeerTexts.N)] string Tag",
        "[property: MinLength(PeerTexts.N)] string Tag",
        "[property: MaxLength(3, ErrorMessage = PeerTexts.A)] string Tag",
        "[property: Minimum(PeerTexts.N)] int Tag",
        "[property: Maximum(PeerTexts.D)] double Tag",
        "[property: OneOf(PeerTexts.A)] string Tag",
        "[property: OneOf(\"b\", PeerTexts.A)] string Tag",
        "[property: OneOf(new string[] { PeerTexts.A })] string Tag",
        "[property: OneOf(typeof(PeerKind))] string Tag",
        "[property: Pattern(PeerTexts.A)] string Tag",
        "[property: MaxItems(PeerTexts.N)] string[] Tag",
        "[property: MinItems(PeerTexts.N)] string[] Tag",
        "[property: Check(PeerTexts.A)] string Tag",
        "[property: Check(typeof(PeerChecks), \"M\")] string Tag",
    ];

    [Fact]
    public void SayOthers()
    {
        foreach (var declared in Others)
        {
            var source = "#nullable enable\nusing Neemle.ApiLite.Validation;\nnamespace Wire { public sealed record Put("
                + declared + "); }";
            var compilation = GeneratorCompileHarness.Compile("Others", source, McpGoldenReferences.All());
            var outcome = GeneratorCompileHarness.Run(
                compilation, new Neemle.ApiLite.Generator.ValidationGenerator(), new PeerTestDoubles.TextGenerator(Peer));
            var told = string.Join(",", outcome.Diagnostics.Select(x => x.Id));
            var emitted = outcome.Text("ApiLite.Validators.g.cs").Split('\n')
                .Where(x => x.Contains("Tag")).Select(x => x.Trim());
            var errors = outcome.Output.GetDiagnostics().Count(x => x.Severity == DiagnosticSeverity.Error);
            Console.WriteLine($"QAKINDS other {declared} || told=[{told}] errors={errors} emitted={string.Join(" ~ ", emitted)}");
        }
    }
}
