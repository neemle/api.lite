using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Xunit;

namespace Neemle.ApiLite.Tests;

internal static class McpEmissionScan
{
    private static readonly Regex Retired = new(
        @"Neemle\.ApiLite\.(McpPermission|I?PermissionDenialAudit)\b|(?<![\w.])(Audit|Stamp)\(",
        RegexOptions.None, TimeSpan.FromSeconds(10));

    internal static void Check(GeneratorDriverRunResult run)
    {
        foreach (var source in run.Results.SelectMany(r => r.GeneratedSources)
                     .Where(s => s.HintName.StartsWith("ApiLite.Mcp", StringComparison.Ordinal)))
            Check(source.SourceText.ToString());
    }

    internal static void Check(string generated) =>
        Assert.Empty(Retired.Matches(generated).Select(m => m.Value));
}
