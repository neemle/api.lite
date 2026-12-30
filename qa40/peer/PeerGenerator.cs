using System.Linq;
using Microsoft.CodeAnalysis;

[Generator]
public sealed class PeerGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        context.RegisterPostInitializationOutput(c => c.AddSource("Early.g.cs",
            "namespace Peers { public static class Early { public const int N = 3; } }"));
        var files = context.AdditionalTextsProvider.Where(t => t.Path.EndsWith("limits.txt"))
            .Combine(context.AnalyzerConfigOptionsProvider).Select((p, ct) =>
            {
                p.Right.GetOptions(p.Left).TryGetValue("build_metadata.AdditionalFiles.ProbeKind", out var kind);
                return int.Parse(p.Left.GetText(ct)!.ToString().Trim()) + int.Parse(kind ?? "100");
            }).Collect();
        var property = context.AnalyzerConfigOptionsProvider.Select((o, _) =>
        {
            o.GlobalOptions.TryGetValue("build_property.ProbeLimit", out var v);
            return int.TryParse(v, out var n) ? n : 1000;
        });
        context.RegisterSourceOutput(files.Combine(property), (spc, pair) => spc.AddSource("Options.g.cs",
            "namespace Peers { public static class Options { public const int N = " + (pair.Left.Sum() + pair.Right) + "; } }"));
        context.RegisterSourceOutput(context.CompilationProvider, (spc, compilation) =>
        {
            spc.AddSource("Texts.g.cs",
                "namespace Peers { public static class Texts { public const string A = \"a\"; public const int N = 3; public const int Zero = 0; } }");
            // Reads ApiLite's output: the compiler shows it, a first pass over the sources does not.
            var endpoints = compilation.SyntaxTrees.Any(t => t.FilePath.EndsWith("ApiLite.Endpoints.g.cs"));
            spc.AddSource("React.g.cs",
                "namespace Peers { public static class React { public const int N = " + (endpoints ? 3 : 7) + "; } }");
            // Depends on what ApiLite wrote from its own value: never settles.
            if (compilation.GetTypeByMetadataName("Wire.Oscillates") != null)
            {
                var validators = compilation.SyntaxTrees.FirstOrDefault(t => t.FilePath.EndsWith("ApiLite.Validators.g.cs"));
                var three = validators != null && validators.ToString().Contains("3333");
                spc.AddSource("Osc.g.cs", "namespace Peers { public static class Osc { public const int N = " + (three ? 4444 : 3333) + "; } }");
            }
            if (compilation.GetTypeByMetadataName("Wire.Money") != null)
                spc.AddSource("Converter.g.cs",
                    "namespace Peers { public sealed class MoneyConverter : System.Text.Json.Serialization.JsonConverter<Wire.Money> {" +
                    " public override Wire.Money Read(ref System.Text.Json.Utf8JsonReader r, System.Type t, System.Text.Json.JsonSerializerOptions o) => new(r.GetDecimal());" +
                    " public override void Write(System.Text.Json.Utf8JsonWriter w, Wire.Money v, System.Text.Json.JsonSerializerOptions o) => w.WriteNumberValue(v.V); } }");
            if (compilation.GetTypeByMetadataName("Wire.Grown") != null)
                spc.AddSource("Grown.g.cs", "#nullable enable\nnamespace Wire { public partial class Grown { public string Extra { get; set; } = \"\"; } }");
        });
    }
}
