using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;

namespace Neemle.ApiLite.Tests;

internal sealed class DeclarationProbeGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context) =>
        DeclarationDiagnostics.Register(context, context.Flag());
}
