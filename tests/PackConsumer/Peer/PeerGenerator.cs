using Microsoft.CodeAnalysis;

namespace PackConsumer.Peer;

// The synthetic, anonymous peer of PackCheck consumer I: a source generator of another library that shares a compiler
// run with the Neemle.ApiLite generators. For each partial type marked [PackConsumer.Peered.PeerExtends] it adds one
// public property (PeerAdded) in a generated tree. A generator never sees another generator's output, so the ApiLite
// generators read the type without it; the compiler appends this tree after every source tree. It reads nothing of
// Neemle.ApiLite and names no real library.
[Generator]
public sealed class PeerGenerator : IIncrementalGenerator
{
    private const string Marker = "PackConsumer.Peered.PeerExtendsAttribute";

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var types = context.SyntaxProvider.ForAttributeWithMetadataName(
            Marker, static (_, _) => true, static (c, _) => (INamedTypeSymbol)c.TargetSymbol);
        context.RegisterSourceOutput(types, static (spc, type) =>
        {
            var kind = type.IsRecord ? "record" : "class";
            var body = $"partial {kind} {type.Name} {{ public int PeerAdded {{ get; set; }} }}";
            var ns = type.ContainingNamespace.ToDisplayString();
            spc.AddSource($"Peer.{type.Name}.g.cs", $"namespace {ns} {{ {body} }}\n");
        });
    }
}
