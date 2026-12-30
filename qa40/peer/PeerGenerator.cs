using Microsoft.CodeAnalysis;

[Generator]
public sealed class PeerGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        context.RegisterPostInitializationOutput(c => c.AddSource("Early.g.cs",
            "namespace Peers { public static class Early { public const int N = 3; } }"));
        context.RegisterSourceOutput(context.CompilationProvider, (spc, compilation) =>
        {
            spc.AddSource("Texts.g.cs",
                "namespace Peers { public static class Texts { public const string A = \"a\"; public const int N = 3; public const int Zero = 0; } }");
            if (compilation.GetTypeByMetadataName("Wire.Money") != null)
                spc.AddSource("Converter.g.cs",
                    "namespace Peers { public sealed class MoneyConverter : System.Text.Json.Serialization.JsonConverter<Wire.Money> {" +
                    " public override Wire.Money Read(ref System.Text.Json.Utf8JsonReader r, System.Type t, System.Text.Json.JsonSerializerOptions o) => new(r.GetDecimal());" +
                    " public override void Write(System.Text.Json.Utf8JsonWriter w, Wire.Money v, System.Text.Json.JsonSerializerOptions o) => w.WriteNumberValue(v.V); } }");
            if (compilation.GetTypeByMetadataName("Wire.Grown") != null)
                spc.AddSource("Grown.g.cs", "namespace Wire { public partial class Grown { public string Extra { get; set; } } }");
        });
    }
}
