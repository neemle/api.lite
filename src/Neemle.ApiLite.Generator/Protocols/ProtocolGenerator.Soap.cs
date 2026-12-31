using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

// What SOAP writes for its marked actions. Nothing yet: each part of the protocol registers its output here.
public sealed partial class ProtocolGenerator
{
    static partial void RegisterSoap(
        IncrementalGeneratorInitializationContext context, IncrementalValuesProvider<MarkedAction> actions)
    {
    }
}
