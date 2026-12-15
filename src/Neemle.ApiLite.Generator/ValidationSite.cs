using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal sealed record ValidationSite(
    IPropertySymbol Declared, ITypeSymbol Type, AttributeData Attribute, IAssemblySymbol From);

internal sealed record MethodResolution(string? Problem, EquatableArray<string> Args)
{
    internal static MethodResolution Refused(CheckRefusal refusal) => new(refusal.Text, []);
}

internal sealed record CheckRefusal(string Why, string Remedy)
{
    internal string Text => Why + ". " + Remedy + ".";
}
