using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal static class DeclarationProvider
{
    internal const string Step = "ApiLiteModelDeclarations";

    internal static IncrementalValueProvider<ModelDeclarations> Read(
        IncrementalGeneratorInitializationContext context, IncrementalValueProvider<bool> standDown) =>
        context.CompilationProvider
            .ReadUnlessStoodDown(standDown, static (compilation, _) => ModelDeclarations.Read(compilation),
                ModelDeclarations.Empty)
            .WithTrackingName(Step);
}
