using System.Collections.Immutable;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace Neemle.ApiLite.Tests;

// One public property a peer adds to a named partial type: the namespace and name of the type, the property's name and
// type, an optional attribute written on it as C# text (for example "[Wire.Hide]") and the kind of type that is
// declared ("class", "record", "struct"). The text is the same whichever double adds it.
internal sealed record PeerMember(
    string Namespace,
    string Type,
    string Name,
    string PropertyType = "int",
    string? Attribute = null,
    string Kind = "class")
{
    public string Text()
    {
        var member = $"{(Attribute is null ? "" : Attribute + " ")}public {PropertyType} {Name} {{ get; set; }}";
        var type = $"partial {Kind} {Type} {{ {member} }}";
        return Namespace.Length == 0 ? type : $"namespace {Namespace} {{ {type} }}";
    }
}

// The two ways a peer of the ApiLite generators puts a member on a type, authored once for every test that needs one
// (APIL-57, APIL-52, APIL-43, APIL-54, APIL-48 reuse them and do not write their own).
//
//   Generator:   a generator in the same driver that adds the member through AddSource. It registers a source output,
//                as a generator that does not run first does, so the ApiLite generators never see it: it is in the
//                compilation Run returns and in no compilation a generator in that driver was given.
//   Materialize: the same text added as an ordinary syntax tree to the compilation before any generator runs, as a
//                peer that materializes its output ahead of the compiler does. The ApiLite generators see it as source.
internal static class PeerTestDoubles
{
    public const string DefaultHintName = "Peer.g.cs";

    public sealed class Generator(PeerMember member, string hintName = DefaultHintName) : IIncrementalGenerator
    {
        public PeerMember Member { get; } = member;

        public void Initialize(IncrementalGeneratorInitializationContext context) =>
            context.RegisterSourceOutput(
                context.CompilationProvider,
                (spc, _) => spc.AddSource(hintName, SourceText.From(Member.Text(), Encoding.UTF8)));
    }

    // The same generator double for a text no PeerMember can state (a constructor, a whole type, a constant): it adds
    // the text as it is.
    public sealed class TextGenerator(string text, string hintName = DefaultHintName) : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context) =>
            context.RegisterSourceOutput(
                context.CompilationProvider,
                (spc, _) => spc.AddSource(hintName, SourceText.From(text, Encoding.UTF8)));
    }

    // Runs the peer generator double and any other generators in ONE driver; the outcome's Output holds what they
    // added.
    public static GeneratorCompileHarness.Outcome Run(
        CSharpCompilation compilation,
        BuildProperties properties,
        PeerMember member,
        string hintName = DefaultHintName,
        params IIncrementalGenerator[] others) =>
        GeneratorCompileHarness.Run(compilation, properties, [new Generator(member, hintName), .. others]);

    public static CSharpCompilation Materialize(
        CSharpCompilation compilation, PeerMember member, string path = "Peer.cs") =>
        GeneratorCompileHarness.Compiles(
            compilation.AddSyntaxTrees(GeneratorCompileHarness.Parse(member.Text(), path: path)));

    internal static readonly TimeSpan AnalyzeBackstop = TimeSpan.FromMinutes(10);

    // Runs analyzers over a compilation the way the compiler does (Compilation.WithAnalyzers) and returns what they
    // reported, an analyzer that threw included (AD0001), under a deadline so a walk that does not end fails its test.
    // The deadline is a backstop of minutes (AnalyzeBackstop), far above what a loaded host makes of a walk that ends.
    // A diagnostic a #pragma suppresses is left out unless reportSuppressed asks for it.
    public static ImmutableArray<Diagnostic> Analyze(
        Compilation compilation, bool reportSuppressed, params DiagnosticAnalyzer[] analyzers) =>
        Analyze(compilation, reportSuppressed, AnalyzeBackstop, analyzers);

    internal static ImmutableArray<Diagnostic> Analyze(
        Compilation compilation, bool reportSuppressed, TimeSpan limit, params DiagnosticAnalyzer[] analyzers)
    {
        using var deadline = new CancellationTokenSource(limit);
        var options = new CompilationWithAnalyzersOptions(
            new AnalyzerOptions([]), null, concurrentAnalysis: true, logAnalyzerExecutionTime: false,
            reportSuppressedDiagnostics: reportSuppressed);
        return compilation.WithAnalyzers([.. analyzers], options)
            .GetAnalyzerDiagnosticsAsync(deadline.Token).GetAwaiter().GetResult();
    }

    public static ImmutableArray<Diagnostic> Analyze(Compilation compilation, params DiagnosticAnalyzer[] analyzers) =>
        Analyze(compilation, false, analyzers);
}
