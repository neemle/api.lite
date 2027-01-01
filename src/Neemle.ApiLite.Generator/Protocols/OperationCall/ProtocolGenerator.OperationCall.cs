using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

// The operation calls: one file for each marked action a call is written for, whatever protocols mark it. A protocol
// reads the call from the MarkedAction of its own read and names it by OperationCallModel.ClassName.
public sealed partial class ProtocolGenerator
{
    private static void RegisterOperationCalls(
        IncrementalGeneratorInitializationContext context, IncrementalValueProvider<ApiLiteBindings> bindings,
        IncrementalValuesProvider<MarkedAction> grpc, IncrementalValuesProvider<MarkedAction> soap)
    {
        var calls = grpc.Collect().Combine(soap.Collect()).SelectMany(static (pair, _) => Once(pair.Left, pair.Right));
        context.RegisterApiLiteOutput(calls.Combine(bindings), static (spc, pair) => spc.AddSource(
            "ApiLite.Operation." + pair.Left.ClassName + ".g.cs", OperationCallEmit.Render(pair.Right, pair.Left)));
    }

    private static ImmutableArray<OperationCallModel> Once(
        ImmutableArray<MarkedAction> grpc, ImmutableArray<MarkedAction> soap) =>
    [
        .. grpc.Concat(soap)
            .Where(x => x.Call is not null)
            .Select(x => x.Call!)
            .GroupBy(x => x.ClassName)
            .Select(x => x.First()),
    ];
}
