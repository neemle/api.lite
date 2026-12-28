using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Tests;

// What the APIL-216 fixtures compile against: the .NET and ASP.NET shared frameworks and the two shipped runtime
// assemblies. No test assembly is referenced, so no [McpTool] a test declares elsewhere can reach the pinned output
// (the generator also reads the actions of referenced assemblies).
internal static class McpGoldenReferences
{
    private static readonly string[] Shipped = ["Neemle.ApiLite.Runtime.dll", "Neemle.JsonLite.Runtime.dll"];

    internal static MetadataReference[] All() =>
    [
        .. GeneratorCompileHarness.PlatformReferences(path => !Framework(Path.GetFileName(path))),
        .. Shipped.Select(file => TestMetadataCache.FromFile(Path.Combine(AppContext.BaseDirectory, file))),
    ];

    private static bool Framework(string file) =>
        file.StartsWith("System.", StringComparison.Ordinal)
        || file.StartsWith("Microsoft.AspNetCore.", StringComparison.Ordinal)
        || file.StartsWith("Microsoft.Extensions.", StringComparison.Ordinal)
        || file is "mscorlib.dll" or "netstandard.dll";
}
