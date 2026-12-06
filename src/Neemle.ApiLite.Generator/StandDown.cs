using System;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Neemle.ApiLite.Generator;

// The one gate every generator goes through. A generator never reads the stand-down property itself: it takes the flag
// from here, with it set to true no READ stage of a generator runs (the stage that reads symbols into a model is
// skipped, and what follows it sees no model) and no OUTPUT is produced, sources and diagnostics alike. A stage that
// reads nothing but a model it has already got (the writer) is gated at the output below as well.
internal static class StandDown
{
    internal static IncrementalValueProvider<bool> Flag(this IncrementalGeneratorInitializationContext context) =>
        context.AnalyzerConfigOptionsProvider.Select(static (o, _) => ApiLiteBindings.From(o.GlobalOptions).PreCompile);

    // A read stage over declaration nodes, for a read that needs a symbol. The first stage of such a pipeline yields only
    // the declaration's SyntaxNode (reference-equal until its tree changes, and retaining no compilation); the gate is
    // next, so a stood-down build never reaches symbol resolution; the symbol is resolved only inside read, from the
    // compilation read is handed, and nothing that holds a symbol, a semantic model or a compilation leaves read: what
    // it returns is compared structurally (EquatableArray), so a node read again to the same model stops the stages
    // after it from running.
    internal static IncrementalValuesProvider<TOut> ReadNodesUnlessStoodDown<TNode, TOut>(
        this IncrementalValuesProvider<TNode> nodes, IncrementalValueProvider<bool> standDown,
        IncrementalValueProvider<Compilation> compilation, Func<Compilation, TNode, CancellationToken, TOut> read) =>
        nodes.Combine(standDown).Where(static pair => !pair.Right).Select(static (pair, _) => pair.Left)
            .Combine(compilation).Select((pair, cancellation) => read(pair.Right, pair.Left, cancellation));

    // The declared symbol of a node, or null when the node's tree is not in the compilation (the compilation moved on).
    internal static TSymbol? DeclaredSymbol<TSymbol>(this Compilation compilation, SyntaxNode node, CancellationToken cancellation)
        where TSymbol : class, ISymbol =>
        compilation.ContainsSyntaxTree(node.SyntaxTree)
            ? compilation.GetSemanticModel(node.SyntaxTree).GetDeclaredSymbol(node, cancellation) as TSymbol
            : null;

    // What read makes of the declared symbol of a node, or nothing when the node has none in this compilation (the
    // compilation moved on). The one place that decision is made, for every read stage over declaration nodes.
    internal static TOut? ReadDeclared<TSymbol, TOut>(
        this Compilation compilation, SyntaxNode node, CancellationToken cancellation, Func<TSymbol, TOut> read)
        where TSymbol : class, ISymbol
        where TOut : class? =>
        compilation.DeclaredSymbol<TSymbol>(node, cancellation) is { } symbol ? read(symbol) : null;

    // A read stage over one input: with the flag true the input is not read and the stage yields standingDown.
    internal static IncrementalValueProvider<TOut> ReadUnlessStoodDown<TIn, TOut>(
        this IncrementalValueProvider<TIn> source, IncrementalValueProvider<bool> standDown,
        Func<TIn, CancellationToken, TOut> read, TOut standingDown) =>
        source.Combine(standDown).Select((pair, cancellation) =>
            pair.Right ? standingDown : read(pair.Left, cancellation));

    internal static void RegisterApiLiteOutput<T>(
        this IncrementalGeneratorInitializationContext context, IncrementalValueProvider<T> source,
        Action<SourceProductionContext, T> action) =>
        context.RegisterSourceOutput(source.Combine(context.Flag()), (spc, pair) =>
        {
            if (!pair.Right) action(spc, pair.Left);
        });

    internal static void RegisterApiLiteOutput<T>(
        this IncrementalGeneratorInitializationContext context, IncrementalValuesProvider<T> source,
        Action<SourceProductionContext, T> action) =>
        context.RegisterSourceOutput(source.Combine(context.Flag()), (spc, pair) =>
        {
            if (!pair.Right) action(spc, pair.Left);
        });
}
