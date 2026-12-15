using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

internal static class McpEmissionScan
{
    private static readonly Regex Retired = new(
        @"Neemle\.ApiLite\.(McpPermission|I?PermissionDenialAudit)\b|(?<![\w.])(Audit|Stamp)\(",
        RegexOptions.None, TimeSpan.FromSeconds(10));

    internal static void Check(GeneratorDriverRunResult run)
    {
        var sources = run.Results.SelectMany(r => r.GeneratedSources).ToList();
        if (!sources.Any(OfMcp)) return;
        foreach (var source in sources.Where(s => OfMcp(s) || s.HintName == RegistrationGenerator.Hint))
            Check(source.SourceText.ToString());
    }

    private static bool OfMcp(GeneratedSourceResult source) =>
        source.HintName.StartsWith("ApiLite.Mcp", StringComparison.Ordinal);

    internal static void Check(string generated) =>
        Assert.Empty(Retired.Matches(generated).Select(m => m.Value));
}
