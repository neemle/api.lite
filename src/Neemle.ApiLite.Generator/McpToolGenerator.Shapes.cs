using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

public sealed partial class McpToolGenerator
{
    // The body shape an action parameter of this type is, null when it is not one: a type no single argument binds
    // (not a scalar, a clearable or a set of them), that is neither a clearable nor a set the wrapper refuses, and that
    // has a positional constructor to bind member by member. The wrapper decides a parameter is a body shape by this,
    // and the body graph (BodyGraph) asks it to know which types a tool's shapes are, so they cannot disagree.
    internal INamedTypeSymbol? BodyShapeOf(ITypeSymbol type) =>
        !BindsOneArgument(type) && ClearableRefusal(type) is null && SetRefusal(type) is null
        && type is INamedTypeSymbol shape && Positional(shape).Length > 0
            ? shape
            : null;
}
