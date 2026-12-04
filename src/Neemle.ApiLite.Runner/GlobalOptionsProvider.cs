using System.Diagnostics.CodeAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Neemle.ApiLite.Runner;

internal sealed class GlobalOptionsProvider(IReadOnlyDictionary<string, string> buildProperties) : AnalyzerConfigOptionsProvider
{
    internal const string OptionKeyPrefix = "ApiLite";

    // The json.lite emitter's own build properties (JsonLiteRootAttributes, JsonLiteIgnoreAttributes, JsonLiteNaming,
    // ...): the compiler's run of the generators reads them, so the runner's run reads them too.
    internal const string EmitterKeyPrefix = "JsonLite";

    // The compiler-visible property that stands the in-compiler generators down. The runner never stands itself down,
    // so it never receives the key, however the options file came by it.
    internal const string StandDownKey = "ApiLitePreCompile";

    // Whether an option is handed to the generators as a build property: every ApiLite* and JsonLite* key but the
    // stand-down key and the probe key (the runner's own, read before the generators run), whatever their case.
    internal static bool Forwards(string key) =>
        (key.StartsWith(OptionKeyPrefix, StringComparison.Ordinal)
            || key.StartsWith(EmitterKeyPrefix, StringComparison.Ordinal))
        && !key.Equals(StandDownKey, StringComparison.OrdinalIgnoreCase)
        && !key.Equals(Bootstrap.ProbeKey, StringComparison.OrdinalIgnoreCase);

    sealed class Options(IReadOnlyDictionary<string, string> values) : AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, [NotNullWhen(true)] out string? value)
        {
            const string prefix = "build_property.";
            if (key.StartsWith(prefix, StringComparison.Ordinal) && values.TryGetValue(key[prefix.Length..], out var v))
            {
                value = v;
                return true;
            }
            value = null;
            return false;
        }
    }

    readonly AnalyzerConfigOptions global = new Options(buildProperties);

    public override AnalyzerConfigOptions GlobalOptions => global;

    public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => global;

    public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => global;
}
