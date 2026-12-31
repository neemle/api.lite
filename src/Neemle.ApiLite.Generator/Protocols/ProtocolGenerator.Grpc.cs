using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

// What gRPC writes for its marked actions. Nothing yet: each part of the protocol registers its output here.
public sealed partial class ProtocolGenerator
{
    static partial void RegisterGrpc(
        IncrementalGeneratorInitializationContext context, IncrementalValuesProvider<MarkedAction> actions)
    {
    }
}
