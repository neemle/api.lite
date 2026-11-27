using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Neemle.ApiLite.Tests;

internal sealed class BuildProperties : AnalyzerConfigOptionsProvider
{
    public static readonly BuildProperties None = new(new Dictionary<string, string>(StringComparer.Ordinal));

    public static readonly BuildProperties WithActorAndUniqueCatch = new(new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["build_property.ApiLiteActorEnter"] = "global::Fixture.Actor.EnterUser",
        ["build_property.ApiLiteUniqueViolationCatch"] = "catch (global::Fixture.UniqueViolation)",
    });

    private readonly Options properties;

    public BuildProperties(IReadOnlyDictionary<string, string> values) =>
        properties = new Options(new Dictionary<string, string>(values, StringComparer.Ordinal));

    public override AnalyzerConfigOptions GlobalOptions => properties;

    public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => properties;

    public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => properties;

    private sealed class Options(Dictionary<string, string> values) : AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, out string value) =>
            values.TryGetValue(key, out value!);
    }
}
