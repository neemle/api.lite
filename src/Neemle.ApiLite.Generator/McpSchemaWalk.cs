using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

// APIL-63: the published outputSchema of an [McpEnvelope] repeated a record in full at every place it is used, so a
// graph in which records are shared grew exponentially with its depth (7 types 9,044 characters, 11 types 145,364).
// Doubling needs a record that two places reach and that holds another such record, so that is where a definition is
// written: once under $defs of the schema document, referenced by "$ref" at each place. A record that holds no such
// record stays in place at each of its places, as it always did (a copy of it is bounded by the places that reach it),
// and so does a record one place reaches: a shape in which no record holds a shared record is byte-identical to what
// it was.
//
// The envelope is walked twice. The first walk counts the places that reach each record and the records each one
// reaches, and visits a record's properties once, however many places reach it, so its cost is linear in the number
// of records; the second writes the schema, a defined record's definition once.
internal sealed class McpSchemaWalk
{
    private readonly Dictionary<INamedTypeSymbol, int> uses = new(McpSchemaSymbolComparer.Instance);
    private readonly Dictionary<INamedTypeSymbol, HashSet<INamedTypeSymbol>> reaches =
        new(McpSchemaSymbolComparer.Instance);
    private readonly Dictionary<INamedTypeSymbol, bool> holds = new(McpSchemaSymbolComparer.Instance);
    private readonly HashSet<INamedTypeSymbol> visited = new(McpSchemaSymbolComparer.Instance);
    private readonly Dictionary<INamedTypeSymbol, string> keys = new(McpSchemaSymbolComparer.Instance);
    private readonly Dictionary<string, string> definitions = new(System.StringComparer.Ordinal);

    public McpSchemaWalk(McpSchemaSettings settings)
    {
        IgnoreNames = settings.IgnoreNames;
        Cache = new SeenMembersCache(settings.PerDeclaration);
    }

    // The ignore attributes the build configures, in the order the codec reads them, and what the walk works out about
    // them once for all the records it visits.
    internal ImmutableArray<string> IgnoreNames { get; }

    internal SeenMembersCache Cache { get; }

    // The records being walked now, outermost first: a record that reaches itself is refused.
    internal List<INamedTypeSymbol> Stack { get; } = [];

    // No schema is read this many records deep; the walk refuses a record nested deeper than that, so no shape of
    // source can run it out of stack.
    internal const int MaxDepth = 64;

    // The refusal for a record the walk must not enter, null for any other: the error that names the type. A record
    // that is already being walked contains itself (an exact cycle). A generic whose definition is already being walked
    // with a SMALLER type holds itself with a growing argument (Box<string> holds Box<List<string>>, which holds
    // Box<List<List<string>>>, and so on): its schema has no end. A generic nested in itself with a smaller argument
    // (Wrapper<Wrapper<string>>) ends and is walked. A record nested MaxDepth deep is not walked either, so no shape
    // of source can run the walk out of stack.
    internal string? Refusal(INamedTypeSymbol type)
    {
        if (Stack.Any(x => SymbolEqualityComparer.Default.Equals(x, type)))
            return $"{type.ToDisplayString()} contains itself. A JSON Schema generated from a cyclic record would "
                + "never terminate, and a depth limit would publish a contract that silently stops describing the "
                + "value at some arbitrary level";
        if (Stack.Count >= MaxDepth)
            return $"{type.ToDisplayString()} is nested more than {MaxDepth} records deep. A JSON Schema generated "
                + "from it would be unreadable, and a walk that deep is not one a schema describes";
        var size = Size(type);
        foreach (var held in Stack)
            if (SymbolEqualityComparer.Default.Equals(held.OriginalDefinition, type.OriginalDefinition)
                && Size(held) < size)
                return $"{type.ToDisplayString()} contains itself with a growing type argument "
                    + $"({held.ToDisplayString()} reaches it). A JSON Schema generated from it would never "
                    + "terminate, since each level holds a larger type than the last";
        return null;
    }

    // How big a type is: itself and everything its type arguments (and an array's element) are spelt with.
    private static int Size(ITypeSymbol type) => type switch
    {
        INamedTypeSymbol named => 1 + named.TypeArguments.Sum(Size),
        IArrayTypeSymbol array => 1 + Size(array.ElementType),
        _ => 1,
    };

    // The second walk, which writes the schema.
    internal bool Emitting { get; private set; }

    // A probe asks whether a property's type can be derived, and writes nothing that is kept: it neither counts a
    // place nor defines a record.
    internal int Probing { get; set; }

    internal void StartEmitting() => Emitting = true;

    // A place that reaches the record, from the record being walked (the envelope itself for a property of it).
    internal void Count(INamedTypeSymbol type)
    {
        uses[type] = uses.GetValueOrDefault(type) + 1;
        var from = Stack[Stack.Count - 1];
        if (!reaches.TryGetValue(from, out var inner))
            reaches[from] = inner = new HashSet<INamedTypeSymbol>(McpSchemaSymbolComparer.Instance);
        inner.Add(type);
    }

    private bool IsShared(INamedTypeSymbol type) => uses.GetValueOrDefault(type) >= 2;

    // Two or more places reach the record and it holds a record two or more places reach: the record that doubles.
    internal bool NeedsDefinition(INamedTypeSymbol type) => IsShared(type) && Holds(type);

    private bool Holds(INamedTypeSymbol type)
    {
        if (holds.TryGetValue(type, out var known)) return known;
        var found = reaches.TryGetValue(type, out var inner) && inner.Any(x => IsShared(x) || Holds(x));
        return holds[type] = found;
    }

    internal bool Visited(INamedTypeSymbol type) => visited.Contains(type);

    internal void MarkVisited(INamedTypeSymbol type) => visited.Add(type);

    internal bool HasDefinition(INamedTypeSymbol type) => definitions.ContainsKey(KeyOf(type));

    internal void Define(INamedTypeSymbol type, string body) => definitions[KeyOf(type)] = body;

    internal string Reference(INamedTypeSymbol type) => McpEnvelopeSchema.Json("#/$defs/" + KeyOf(type));

    // The members of the type's name that a JSON pointer carries without escaping, so the reference reads as the
    // type does: ASCII letters and digits, '.' and '_', anything else becoming '_'. The name is the type's own, without
    // the annotation of a nullable reference (Address? and Address are one record, so one key), and two types whose
    // names agree after that get a number.
    internal string KeyOf(INamedTypeSymbol type)
    {
        if (keys.TryGetValue(type, out var known)) return known;
        var spelt = new string(type.WithNullableAnnotation(NullableAnnotation.None).ToDisplayString(Plain)
            .Select(ch => ch is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '.' or '_'
                ? ch
                : '_').ToArray());
        var key = spelt;
        for (var n = 2; keys.ContainsValue(key); n++) key = spelt + "_" + n;
        keys[type] = key;
        return key;
    }

    private static readonly SymbolDisplayFormat Plain = SymbolDisplayFormat.CSharpErrorMessageFormat;

    // ,"$defs":{...} in key order, or nothing when no record is shared.
    internal string Definitions() =>
        definitions.Count == 0
            ? ""
            : ",\"$defs\":{" + string.Join(",", definitions.OrderBy(d => d.Key, System.StringComparer.Ordinal)
                .Select(d => McpEnvelopeSchema.Json(d.Key) + ":{" + d.Value + "}")) + "}";
}
