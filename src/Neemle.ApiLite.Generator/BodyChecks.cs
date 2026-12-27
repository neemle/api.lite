using System.Collections.Generic;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal sealed class BodyChecks(IAssemblySymbol assembly, OpenApiWireSettings? wire, bool list = false)
{
    private readonly Dictionary<INamedTypeSymbol, (bool Validate, bool Restful)> known =
        new(SymbolEqualityComparer.Default);

    internal int Reads { get; private set; }

    internal (bool Validate, bool Restful) Of(INamedTypeSymbol type)
    {
        if (known.TryGetValue(type, out var checks)) return checks;
        Reads++;
        var validate = ValidationGenerator.HasValidator(type, assembly);
        var rest = wire is not null && ValidationGenerator.HasRestValidator(type, wire, list);
        return known[type] = (validate, rest);
    }
}
