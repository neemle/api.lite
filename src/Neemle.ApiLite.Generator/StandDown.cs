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

    // A read stage over many inputs: with the flag true no input is read and the stage yields nothing.
    internal static IncrementalValuesProvider<TOut> ReadUnlessStoodDown<TIn, TOut>(
        this IncrementalValuesProvider<TIn> source, IncrementalValueProvider<bool> standDown,
        Func<TIn, CancellationToken, TOut> read) =>
        source.Combine(standDown).Where(static pair => !pair.Right).Select((pair, cancellation) =>
            read(pair.Left, cancellation));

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
