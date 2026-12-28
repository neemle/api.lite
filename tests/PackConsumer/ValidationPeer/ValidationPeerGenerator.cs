using Microsoft.CodeAnalysis;

namespace PackConsumer.ValidationPeer;

// The synthetic peer of PackCheck consumer V: for each partial type marked [PackConsumer.ValidatedPeer.PeerRules] it
// implements the partial property Code, putting a validation attribute on it, and adds the property Extra with one. It
// names the attribute by its full name and reads nothing else of Neemle.ApiLite.
[Generator]
public sealed class ValidationPeerGenerator : IIncrementalGenerator
{
    private const string Marker = "PackConsumer.ValidatedPeer.PeerRulesAttribute";

    private const string Rule = "[global::Neemle.ApiLite.Validation.MinLength(3)]";

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var types = context.SyntaxProvider.ForAttributeWithMetadataName(
            Marker, static (_, _) => true, static (c, _) => (INamedTypeSymbol)c.TargetSymbol);
        context.RegisterSourceOutput(types, static (spc, type) =>
        {
            var existing = $"{Rule} public partial string Code {{ get => _code; set => _code = value; }}";
            var added = $"{Rule} public string Extra {{ get; set; }} = \"\";";
            var body = $"partial class {type.Name} {{ private string _code = \"\"; {existing} {added} }}";
            var ns = type.ContainingNamespace.ToDisplayString();
            spc.AddSource($"Peer.{type.Name}.g.cs", $"#nullable enable\nnamespace {ns} {{ {body} }}\n");
        });
    }
}
