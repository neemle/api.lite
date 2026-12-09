using System;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal static class ModelBinding
{
    internal static string? Of(
        ModelDeclarations declarations, EquatableArray<string> tokens, IParameterSymbol parameter)
    {
        var type = DeclaredTypes.Qualified(parameter.Type);
        return tokens.FirstOrDefault(t =>
            string.Equals(t, parameter.Name, StringComparison.OrdinalIgnoreCase)
            && declarations.Models.Any(m => m.Token == t && m.IdType == type));
    }
}
