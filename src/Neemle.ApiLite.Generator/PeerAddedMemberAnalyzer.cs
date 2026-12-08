using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Neemle.ApiLite.Generator;

// APILITE031: a public property of a type the ApiLite generators read that they never saw. Another generator in the
// same compiler run can add a member to such a type (a partial declaration); generators of one run never see each
// other's output, so the JSON codec, the OpenAPI and MCP schemas and the validators the ApiLite generators emit leave
// the member out. SeenMembersGenerator writes the members it saw as assembly metadata (the manifest, see SeenMembers);
// this analyzer diffs the FINAL symbols of each manifest type against it and reports the names the manifest lacks.
//
// It never looks at where a declaration came from: a member written in a source file, or into a file a peer
// materialized before the compiler ran, is in the manifest; a member a generator added in the same run is not. The
// members of a type are SeenMembers.Members, the one predicate the manifest writer uses, with the ignore names the
// manifest carries (in its order, which is their precedence), so this analyzer reads no build property and loads
// neither the JSON emitter nor the composer. A base type a peer gives a manifest type adds the base's properties
// without an own property name, so the manifest also records each type's base (SeenMembers.BasePrefix) and a type
// whose final base is not the recorded one is reported with the members of the part of the base chain the recorded
// chain lacked.
//
// Silent, by design: no manifest; a manifest without the ignore entry, or one that states an entry twice with two
// values (malformed, never written by the generator); a compilation without the ApiLite runtime; a type the manifest
// does not name (one no ApiLite artifact reads, or one a peer defines as a whole). Limits, each pinned by a test: a
// peer that adds only an attribute to an existing member, or only a constructor, adds no property name; and a member
// whose ignore condition the ApiLite generators could not resolve (a constant a peer defines) counts as ignored in
// the manifest, so it is reported once the final symbols resolve the condition to a value that keeps it on the wire.
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class PeerAddedMemberAnalyzer : DiagnosticAnalyzer
{
    internal const string Id = "APILITE031";

    // The runtime types a consumer of the ApiLite generators references; a compilation with neither has no artifact.
    private const string ControllerMarker = "Neemle.ApiLite.ApiControllerAttribute";
    private const string ToolMarker = "Neemle.ApiLite.McpToolAttribute";
    private const string MetadataAttribute = "System.Reflection.AssemblyMetadataAttribute";

    internal static readonly DiagnosticDescriptor PeerAddedMember = new(
        Id,
        "A property was added to a type the ApiLite generators read, after they read it",
        "{0} has public {1} {2} that the ApiLite generators did not see, so any JSON codec, OpenAPI or MCP schema "
        + "and validator they generate leaves {3} out. Make the member part of the source the ApiLite generators "
        + "read, for example by writing the peer's output to a source file before the compiler runs, as the peer "
        + "generator contract (docs/peer-generators.md) describes.",
        "ApiLite", DiagnosticSeverity.Warning, true);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = [PeerAddedMember];

    public override void Initialize(AnalysisContext context)
    {
        // A type whose declarations all sit in files the compiler treats as generated is still diffed and reported.
        context.ConfigureGeneratedCodeAnalysis(
            GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(static start =>
        {
            var compilation = start.Compilation;
            if (!HasRuntime(compilation) || Manifest.Read(compilation) is not { } manifest) return;
            // The order of the trees is read once per compilation, and only when a partial type needs it.
            var order = new Lazy<Dictionary<SyntaxTree, int>>(() => TreeOrder(compilation));
            var cache = new SeenMembersCache(manifest.PerDeclaration);
            start.RegisterSymbolAction(c => Check(c, order, manifest, cache), SymbolKind.NamedType);
        });
    }

    // A name two referenced assemblies both define is not absent (GetTypeByMetadataName answers null for it), so the
    // lookup asks for every type of the name.
    private static bool HasRuntime(Compilation compilation) =>
        !compilation.GetTypesByMetadataName(ControllerMarker).IsEmpty
        || !compilation.GetTypesByMetadataName(ToolMarker).IsEmpty;

    private static Dictionary<SyntaxTree, int> TreeOrder(Compilation compilation)
    {
        var order = new Dictionary<SyntaxTree, int>();
        foreach (var tree in compilation.SyntaxTrees) order[tree] = order.Count;
        return order;
    }

    private static void Check(
        SymbolAnalysisContext context,
        Lazy<Dictionary<SyntaxTree, int>> order,
        Manifest manifest,
        SeenMembersCache cache)
    {
        // Registered for named types only, so the symbol is one.
        var type = (INamedTypeSymbol)context.Symbol;
        // The full metadata name is built only for a type whose simple name some manifest key ends with.
        if (!manifest.SimpleNames.Contains(type.MetadataName)
            || manifest.Seen(SymbolNames.MetadataName(type)) is not { } seen) return;
        var added = SeenMembers.Members(type, manifest.IgnoreNames, cache)
            .Where(name => !seen.Contains(name))
            .Concat(BaseAdded(type, manifest, cache, seen))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (added.Length == 0) return;
        context.ReportDiagnostic(Diagnostic.Create(
            PeerAddedMember,
            Declaration(type.DeclaringSyntaxReferences, order, context.CancellationToken),
            type.ToDisplayString(),
            added.Length == 1 ? "property" : "properties",
            string.Join(", ", added),
            added.Length == 1 ? "it" : "them"));
    }

    // The properties a peer added by giving the type a base: when the final base differs from the one the manifest
    // recorded, the members (SeenMembers.Members, the one predicate) of each type of the new base chain that the
    // recorded chain did not hold. The recorded chain is the recorded base and the bases the manifest records for
    // it in turn; a manifest with no base entry for the type says nothing about its base (an older one).
    private static IEnumerable<string> BaseAdded(
        INamedTypeSymbol type, Manifest manifest, SeenMembersCache cache, HashSet<string> seen)
    {
        if (!manifest.Bases.TryGetValue(SymbolNames.MetadataName(type), out var recorded)
            || recorded == SeenMembers.BaseOf(type)) yield break;
        var known = manifest.Chain(recorded);
        for (var next = type.BaseType; next is { SpecialType: not (SpecialType.System_Object
                 or SpecialType.System_ValueType) }; next = next.BaseType)
        {
            if (known.Contains(SymbolNames.MetadataName(next.OriginalDefinition))) continue;
            foreach (var name in SeenMembers.Members(next.OriginalDefinition, manifest.IgnoreNames, cache))
                if (!seen.Contains(name)) yield return name;
        }
    }

    // The declaration the author wrote: of the declarations of a partial type, the one whose tree comes first in the
    // compilation (the compiler appends the trees a generator adds after the trees of the source), then the first in
    // its tree. The location is the name of the type, so a #pragma before the declaration covers it.
    internal static Location Declaration(
        ImmutableArray<SyntaxReference> references, Lazy<Dictionary<SyntaxTree, int>> order,
        CancellationToken cancellation)
    {
        if (references.IsEmpty) return Location.None;
        var first = references.Length == 1
            ? references[0]
            : references
                .OrderBy(r => order.Value.TryGetValue(r.SyntaxTree, out var at) ? at : int.MaxValue)
                .ThenBy(r => r.Span.Start)
                .First();
        var span = first.GetSyntax(cancellation) is BaseTypeDeclarationSyntax declaration
            ? declaration.Identifier.Span
            : first.Span;
        return Location.Create(first.SyntaxTree, span);
    }

    // The manifest as the ApiLite generator wrote it: the member names it saw per type metadata name, and the ignore
    // names the lists were made with. Reading never throws: an attribute that is not a pair of strings is not an
    // entry. A key stated twice with the same value is one entry; with two values the manifest is malformed.
    private sealed class Manifest(
        ImmutableArray<string> ignoreNames, Dictionary<string, string> types, Dictionary<string, string> bases)
    {
        public ImmutableArray<string> IgnoreNames { get; } = ignoreNames;

        // The lists were made under the System.Text.Json path (SeenMembers.PerDeclarationKey).
        public bool PerDeclaration { get; init; }

        // The base type each manifest type had when the generators read it, by type metadata name ("" for none).
        public Dictionary<string, string> Bases { get; } = bases;

        // The base and the bases the manifest records for it in turn (a base that is itself a manifest type has its
        // own entry), as a set of metadata names; a cycle or an unrecorded base ends the walk.
        public HashSet<string> Chain(string recorded)
        {
            var chain = new HashSet<string>(StringComparer.Ordinal);
            for (var next = recorded; next.Length > 0 && chain.Add(next); next = Bases.GetValueOrDefault(next) ?? "")
            {
            }
            return chain;
        }

        // The member lists as written, by type metadata name: a list is split only for a type that is diffed (a
        // manifest may name any number of types the compilation does not hold, each with a long list).
        public Dictionary<string, string> Types { get; } = types;

        // A payload shared by many types is split once (the sets are only read).
        private readonly ConcurrentDictionary<string, HashSet<string>> parsed = new(StringComparer.Ordinal);

        public HashSet<string>? Seen(string key) =>
            Types.TryGetValue(key, out var list)
                ? parsed.GetOrAdd(list, l => new HashSet<string>(Names(l), StringComparer.Ordinal))
                : null;

        // The last segment of each key (after the last '.' or '+'), as a type's MetadataName spells it; ordinal.
        public HashSet<string> SimpleNames { get; } =
            new(types.Keys.Select(k => k.Substring(k.LastIndexOfAny(['.', '+']) + 1)), StringComparer.Ordinal);

        public static Manifest? Read(Compilation compilation)
        {
            if (Entries(compilation) is not { } entries || !entries.TryGetValue(SeenMembers.IgnoreKey, out var ignore))
                return null;
            var types = new Dictionary<string, string>(StringComparer.Ordinal);
            var bases = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (key, value) in entries)
            {
                if (key.StartsWith(SeenMembers.BasePrefix, StringComparison.Ordinal))
                    bases[key.Substring(SeenMembers.BasePrefix.Length)] = value;
                else if (key.Length > SeenMembers.Prefix.Length && key != SeenMembers.IgnoreKey
                    && key != SeenMembers.PerDeclarationKey)
                    types[key.Substring(SeenMembers.Prefix.Length)] = value;
            }
            // A name listed twice decides nothing the first did not (the first match wins): each stays once, in order.
            return new Manifest([.. Names(ignore)], types, bases)
            {
                PerDeclaration = entries.ContainsKey(SeenMembers.PerDeclarationKey),
            };
        }

        // The prefixed entries (member lists, ignore names, bases) by key, null when a key has two values.
        private static Dictionary<string, string>? Entries(Compilation compilation)
        {
            var entries = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var attribute in compilation.Assembly.GetAttributes())
            {
                if (Entry(attribute) is not { } entry) continue;
                if (!entries.TryAdd(entry.Key, entry.Value) && entries[entry.Key] != entry.Value) return null;
            }
            return entries;
        }

        // The key and value of an AssemblyMetadata attribute of two strings whose key has the manifest prefix.
        private static KeyValuePair<string, string>? Entry(AttributeData attribute)
        {
            // The simple name first: the full name is built only for an attribute that could be the metadata one.
            if (attribute.ResolvedClass() is not { MetadataName: "AssemblyMetadataAttribute" } type
                || SymbolNames.MetadataName(type) != MetadataAttribute
                || attribute.ConstructorArguments is not
                [
                    { Kind: TypedConstantKind.Primitive, Value: string key },
                    { Kind: TypedConstantKind.Primitive, Value: string value },
                ]
                || !(key.StartsWith(SeenMembers.Prefix, StringComparison.Ordinal)
                    || key.StartsWith(SeenMembers.BasePrefix, StringComparison.Ordinal))) return null;
            return new KeyValuePair<string, string>(key, value);
        }

        // The distinct names of a comma list in first-occurrence order, none empty. A name is allocated once however
        // often the list repeats it (a list of millions of copies of one name costs one string).
        private static List<string> Names(string list)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var known = seen.GetAlternateLookup<ReadOnlySpan<char>>();
            var names = new List<string>();
            foreach (var range in list.AsSpan().Split(','))
            {
                var token = list.AsSpan(range);
                if (token.IsEmpty || known.Contains(token)) continue;
                var name = token.ToString();
                seen.Add(name);
                names.Add(name);
            }
            return names;
        }
    }
}
