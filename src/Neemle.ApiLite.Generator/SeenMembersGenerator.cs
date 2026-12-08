using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Builders;
using Neemle.CSharpComposer.Model;

namespace Neemle.ApiLite.Generator;

// Writes the MANIFEST of the members the ApiLite generators saw, as assembly metadata: one entry per source-declared
// type of the body graph (key SeenMembers.Key, value the ordinal comma-joined SeenMembers.Members of the type, empty
// for a type with no readable member) and the entry SeenMembers.IgnoreKey with the effective ignore names in the order
// the codec reads them (the order is the precedence the predicate applies, so it is never sorted). Generators in one
// Roslyn driver never see each other's output, so a member a peer generator adds to a type is in no list: the
// analyzer diffs the final symbols against this manifest to find it. It reads the INPUT compilation, which is what
// every other generator of this package reads, and it does not depend on ApiLiteJson: the graph and the lists are the
// same whichever JSON path serves the assembly. An empty graph writes no file, and a manifest that is absent means
// the assembly was not generated here.
[Generator]
public sealed class SeenMembersGenerator : IIncrementalGenerator
{
    internal const string HintName = "ApiLite.SeenMembers.g.cs";

    // The name of the one pipeline step that renders the manifest; its output is text, so a compilation that changes
    // without changing the manifest leaves the output Unchanged and the source output is not run again.
    internal const string ManifestStep = "ApiLiteSeenMembersManifest";

    private const string Metadata = "global::System.Reflection.AssemblyMetadata";

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var settings = context.AnalyzerConfigOptionsProvider.Select(static (o, _) => Settings.From(o.GlobalOptions));
        var manifest = context.CompilationProvider.Combine(settings).Select(static (pair, cancellation) =>
        {
            var (compilation, settings) = pair;
            if (settings.Bindings.PreCompile) return null;
            var graph = BodyGraph.Of(compilation, settings.Bindings, settings.RootAttributes, cancellation);
            return graph.Types.IsEmpty ? null : Render(graph.Types, settings, cancellation);
        }).WithTrackingName(ManifestStep);
        context.RegisterApiLiteOutput(manifest, static (spc, text) =>
        {
            if (text is not null) spc.AddSource(HintName, text);
        });
    }

    private static string Render(
        ImmutableArray<INamedTypeSymbol> types, Settings settings, System.Threading.CancellationToken cancellation)
    {
        var ignoreNames = settings.IgnoreNames;
        var document = Cs.Document().Header(CsEmit.Header).Attribute(Entry(SeenMembers.IgnoreKey, ignoreNames));
        var cache = new SeenMembersCache(settings.Bindings.IgnoreNames.PerDeclaration);
        if (cache.PerDeclaration && PerDeclarationMatters(types, ignoreNames))
            document = document.Attribute(Entry(SeenMembers.PerDeclarationKey, []));
        foreach (var type in types)
        {
            cancellation.ThrowIfCancellationRequested();
            document = document.Attribute(Entry(SeenMembers.Key(type), SeenMembers.Members(type, ignoreNames, cache)));
            var baseName = SeenMembers.BaseOf(type);
            document = document.Attribute(Entry(SeenMembers.BaseKey(type), baseName.Length == 0 ? [] : [baseName]));
        }
        return document.Render();
    }

    private static bool PerDeclarationMatters(ImmutableArray<INamedTypeSymbol> types, ImmutableArray<string> names)
    {
        var slot = new SeenMembersCache();
        return types.Any(type => SeenMembers.PerDeclarationMatters(type, names, slot));
    }

    private static CsAttribute Entry(string key, ImmutableArray<string> names) =>
        Cs.Attribute(
            Cs.Type(Metadata),
            new AttributeArgument(Cs.Literal(key), null, false),
            new AttributeArgument(Cs.Literal(string.Join(",", names)), null, false)) with { Target = "assembly" };

    // The three inputs of the graph and the lists, read once through the helpers the codec generator itself uses, so a
    // root or an ignore name that counts for the codec counts here. The ignore names are those of the JSON path of the
    // build (ApiLiteBindings.IgnoreNames): the configured names under json.lite, the three defaults System.Text.Json
    // reads under stj, so a manifest and the analyzer that reads it never skip a member the serializer writes.
    private sealed record Settings(
        ApiLiteBindings Bindings, ImmutableArray<string> RootAttributes, ImmutableArray<string> IgnoreNames)
    {
        public static Settings From(Microsoft.CodeAnalysis.Diagnostics.AnalyzerConfigOptions options)
        {
            var bindings = ApiLiteBindings.From(options);
            return new(bindings, JsonCodecGenerator.RootAttributesOf(options), bindings.IgnoreNames);
        }
    }
}
