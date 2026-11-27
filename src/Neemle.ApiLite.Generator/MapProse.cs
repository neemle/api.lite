using System.Linq;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal static class MapProse
{
    internal const string McpKey = "Neemle.ApiLite.McpMapProse";
    internal const string OpenApiKey = "Neemle.ApiLite.OpenApiMapProse";

    internal const string Default =
        "The keys of this object are configured at run time, so this schema declares the container and does not "
        + "enumerate its keys.";

    internal static string Read(Compilation compilation, string key)
    {
        if (Stated(compilation.Assembly, key) is { } own) return own;
        var referenced = compilation.SourceModule.ReferencedAssemblySymbols
            .Select(a => Stated(a, key))
            .OfType<string>()
            .Distinct(System.StringComparer.Ordinal)
            .ToList();
        return referenced.Count == 1 ? referenced[0] : Default;
    }

    private static string? Stated(IAssemblySymbol assembly, string key) =>
        assembly.GetAttributes()
            .Where(a => a.AttributeClass?.ToDisplayString() == "System.Reflection.AssemblyMetadataAttribute"
                        && a.ConstructorArguments.Length == 2
                        && a.ConstructorArguments[0].Value as string == key)
            .Select(a => a.ConstructorArguments[1].Value as string)
            .FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));
}
