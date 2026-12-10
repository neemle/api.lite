using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal static class DeclarationAttributes
{
    internal const string Model = "Neemle.ApiLite.Declarations.ApiLiteModelAttribute";
    internal const string Gate = "Neemle.ApiLite.Declarations.ApiLiteGateAttribute";
    internal const string Facts = "Neemle.ApiLite.Declarations.ApiLiteFactsAttribute";
    internal const string DenialAudit = "Neemle.ApiLite.Declarations.ApiLiteDenialAuditAttribute";
    internal const string WriteAudit = "Neemle.ApiLite.Declarations.ApiLiteWriteAuditAttribute";

    internal static List<AttributeData> Of(Compilation compilation, string name) =>
        compilation.Assembly.GetAttributes().Where(a => a.ClassName() == name).ToList();

    internal static string? Text(this AttributeData attribute, int index) =>
        attribute.ConstructorArguments.ElementAtOrDefault(index).Value as string;

    internal static ITypeSymbol? TypeArg(this AttributeData attribute, int index) =>
        attribute.ConstructorArguments.ElementAtOrDefault(index).Value is ITypeSymbol
        {
            TypeKind: not TypeKind.Error,
        } type
            ? type
            : null;

    internal static string? Named(this AttributeData attribute, string name) =>
        attribute.NamedArguments.FirstOrDefault(n => n.Key == name).Value.Value as string;
}
