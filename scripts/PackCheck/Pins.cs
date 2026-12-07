using System.Xml.Linq;

namespace PackCheck;

// What the package check compares the package with: its version (from the file name) and the three pins of
// Directory.Build.props (Neemle.CSharpComposer, Microsoft.CodeAnalysis.CSharp, Neemle.JsonLite).
internal sealed record Pins(string Version, string Composer, string Roslyn, string JsonLite)
{
    internal static Pins Read(string root, string version)
    {
        var props = XDocument.Load(Path.Combine(root, "Directory.Build.props"));
        string Prop(string name) => props.Descendants(name).Select(e => e.Value).FirstOrDefault() ?? "";
        return new Pins(version, Prop("ApiLiteComposerVersion"), Prop("ApiLiteRoslynVersion"),
            Prop("ApiLiteJsonLiteVersion"));
    }
}
