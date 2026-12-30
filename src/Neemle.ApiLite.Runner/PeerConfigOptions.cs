using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Neemle.ApiLite.Runner;

// The analyzer-config options of the project, served to the other generators as the compiler serves them: the build
// properties and file metadata reach them through the files MSBuild generates.
internal sealed class PeerConfigOptions(AnalyzerConfigSet set) : AnalyzerConfigOptionsProvider
{
    sealed class Options(ImmutableDictionary<string, string> values) : AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, [NotNullWhen(true)] out string? value) =>
            values.TryGetValue(key, out value);
    }

    public override AnalyzerConfigOptions GlobalOptions { get; } = new Options(set.GlobalConfigOptions.AnalyzerOptions);

    public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => Of(tree.FilePath);

    public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => Of(textFile.Path);

    AnalyzerConfigOptions Of(string path) => new Options(set.GetOptionsForSourcePath(path).AnalyzerOptions);
}
