using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Text.Json.Serialization;
using Microsoft.CodeAnalysis;
using Neemle.JsonLite.Emit;

namespace Neemle.ApiLite.Generator;

// APIL-222: the types of an action's request body and of its result, each described once, with the wire names of their
// members in wire order. Which members and under which names is asked of REST's own readers (OpenApiBodySchema for a
// request, WireMembers for what the codec writes), and whether a type can be read is asked of the codec itself. It is
// a value (two reads of one action are equal), holds no Roslyn symbol and constructs nothing.
internal sealed record WireShape(
    EquatableArray<WireShape.Member> Bodies, EquatableArray<WireShape.Message> Requests, WireShape.Value? Result,
    EquatableArray<WireShape.Message> Results, EquatableArray<string> Reasons)
{
    // What a value is on the wire. Refused is a value that has no description: Reasons says why.
    internal enum Form { Scalar, Enum, Json, Object, List, Map, Refused }

    // Type names a scalar or an enum, and for an object the Id of its message; Element is the value of a list or of a
    // map. Json is a value told as JSON text.
    internal sealed record Value(Form Form, string Type = "", Value? Element = null);

    internal sealed record Member(string Name, Value Value);

    internal sealed record Message(string Id, EquatableArray<Member> Members);

    // The operation is the reading of the same action; the settings are the ones REST's generators read the build by.
    internal static WireShape Of(
        IMethodSymbol action, Operation operation, Compilation compilation, OpenApiWireSettings wire,
        ApiLiteBindings bindings)
    {
        var settings = wire.In(compilation);
        var reasons = new List<string>();
        var read = new Walk(compilation, settings, false, reasons);
        var bodies = action.Parameters.Zip(operation.Parameters, (symbol, sent) => (symbol.Type, Sent: sent))
            .Where(x => x.Sent.Role == ParameterRole.Body)
            .Select(x => new Member(x.Sent.Name, read.Site(x.Type, null, x.Sent.Name, 0)))
            .ToImmutableArray();
        var written = new Walk(compilation, settings, true, reasons);
        var result = operation.Returns.Carrier == bindings.Outcome
            ? written.Site(ApiGenerator.OutcomeShape(action.ReturnType)!.TypeArguments[0], null, "result", 0)
            : null;
        return new WireShape(bodies, read.Finish(), result, written.Finish(), [.. reasons]);
    }

    // One side of an action: the request, read, or the result, written.
    private sealed class Walk(
        Compilation compilation, OpenApiWireSettings wire, bool written, List<string> reasons)
    {
        // The limit json.lite's planner puts on the parts of one closed type. A generic that nests itself with a
        // growing argument passes it, or the depth limit, and no name is spelt for a type beyond it.
        private const int MaxParts = 256;

        private static readonly Value Text = new(Form.Json);

        private readonly OpenApiBodySchema rest = new(wire, compilation.Assembly);
        private readonly SeenMembersCache cache = new(wire.Ignore.PerDeclaration);
        private readonly HashSet<string> found = new(System.StringComparer.Ordinal);
        private readonly Queue<(INamedTypeSymbol Type, string Id, string Path, int Depth)> pending = new();
        private readonly List<(ITypeSymbol Type, string Path)> sites = [];
        private readonly List<string> refusedAt = [];

        // A root or a member: the places a reason of the codec is told at.
        internal Value Site(ITypeSymbol type, ISymbol? member, string path, int depth)
        {
            var value = Of(type, member, path, depth);
            if (value.Form != Form.Json) sites.Add((type, path));
            return value;
        }

        // The messages in the order their types are first met, level by level, members in wire order.
        internal ImmutableArray<Message> Finish()
        {
            var messages = new List<Message>();
            while (pending.Count > 0)
            {
                var next = pending.Dequeue();
                messages.Add(new Message(next.Id, Members(next.Type, next.Path, next.Depth)));
            }

            if (!wire.SystemTextJson) AskCodec();
            return [.. messages];
        }

        private ImmutableArray<Member> Members(INamedTypeSymbol type, string path, int depth)
        {
            var members = new List<Member>();
            foreach (var (member, spelt) in written ? Written(type) : Read(type))
                if (spelt is { } name)
                    members.Add(new Member(
                        name, Site(OpenApiBodySchema.TypeOf(member), member, path + "." + name, depth)));
            return [.. members];
        }

        private IEnumerable<(ISymbol Member, string? Name)> Read(INamedTypeSymbol type) =>
            rest.Members(type).Select(member => (member, rest.Name(member)));

        // The codec's properties, then the fields, which only the System.Text.Json path has on the wire. The codec's
        // list has already decided the ignore attributes of an override chain, so a property is only spelt here.
        private IEnumerable<(ISymbol Member, string? Name)> Written(INamedTypeSymbol type) =>
            WireMembers.InWriteOrder(type, compilation, wire.Ignore, cache, rest.Spelled)
                .Where(property => !rest.Flattened(property))
                .Select(property => ((ISymbol)property, (string?)rest.Spelled(property)))
                .Concat(Read(type).Where(x => x.Member is IFieldSymbol));

        private Value Of(ITypeSymbol declared, ISymbol? member, string path, int depth)
        {
            if (Oversized(declared))
                return Refuse(path, "a type of more than " + MaxParts + " parts, as a generic that nests itself "
                    + "with a growing argument becomes, has no end to describe");
            var (read, target) = rest.Opening(declared);
            if (target.TypeKind == TypeKind.TypeParameter)
                return Refuse(path, "'" + target.Name + "' is an open generic parameter");
            if (OpenApiBodySchema.IsAnyJson(target)) return Text;
            if (OpenApiBodySchema.IsFieldObject(target))
                return OpenApiBodySchema.DictionaryContract(target) is null ? Text : new Value(Form.Map, Element: Text);
            // "" is how REST publishes a value the host converts itself.
            if (rest.Stated(read, target, member) is "" || OpenApiBodySchema.Unopened(target) is not null)
                return Text;
            return Shaped(target, path, depth);
        }

        private Value Shaped(ITypeSymbol target, string path, int depth)
        {
            if (target.TypeKind == TypeKind.Enum) return new Value(Form.Enum, OpenApiBodySchema.Identity(target));
            if (OpenApiBodySchema.Scalar(target) is not null)
                return new Value(Form.Scalar, OpenApiBodySchema.Identity(target));
            // A type of the application is expanded into its members, whatever collection it also is.
            if (OpenApiBodySchema.Referable(target) is { } named) return Reference(named, path, depth);
            // A list or a map is a level of its own, as in the OpenAPI document: an interface can collect itself.
            if (depth >= OpenApiBodySchema.MaxDepth) return TooDeep(path);
            if (OpenApiBodySchema.DictionaryContract(target) is { } entries)
                return entries.TypeArguments[0].SpecialType == SpecialType.System_String
                    ? new Value(Form.Map, Element: Of(entries.TypeArguments[1], null, path + "{}", depth + 1))
                    : Refuse(path, "the keys of a dictionary must be strings");
            return OpenApiBodySchema.Item(target) is { } item
                ? new Value(Form.List, Element: Of(item, null, path + "[]", depth + 1))
                : Refuse(path, "'" + target.ToDisplayString() + "' has no JSON shape REST reads");
        }

        // A type met before is only referred to, which is what ends a type that contains itself.
        private Value Reference(INamedTypeSymbol type, string path, int depth)
        {
            var id = OpenApiBodySchema.Identity(type);
            if (!found.Contains(id))
            {
                if (depth >= OpenApiBodySchema.MaxDepth) return TooDeep(path);
                if (found.Count >= OpenApiBodySchema.MaxTypes)
                    return Refuse(path, "more than " + OpenApiBodySchema.MaxTypes + " types are reached");
                found.Add(id);
                pending.Enqueue((type, id, path, depth + 1));
            }

            return new Value(Form.Object, id);
        }

        private Value TooDeep(string path) =>
            Refuse(path, "types are nested more than " + OpenApiBodySchema.MaxDepth + " deep");

        private Value Refuse(string path, string why)
        {
            refusedAt.Add(path);
            reasons.Add(path + ": " + why);
            return new Value(Form.Refused);
        }

        // Counted without recursion and left early: the parts of a type can grow exponentially with its nesting.
        private static bool Oversized(ITypeSymbol type)
        {
            var parts = new Stack<ITypeSymbol>();
            parts.Push(type);
            for (var count = 0; parts.Count > 0; count++)
            {
                if (count == MaxParts) return true;
                var part = parts.Pop();
                if (part is IArrayTypeSymbol array) parts.Push(array.ElementType);
                if (part is not INamedTypeSymbol named) continue;
                foreach (var argument in named.TypeArguments) parts.Push(argument);
                if (named.ContainingType is { } outer) parts.Push(outer);
            }

            return false;
        }

        // The codec plans every type it reads or writes, and an error of its plan is a type it cannot. A place on the
        // way to one the walk has refused is not asked about, since its reason is told. The codec's reason is told at
        // the deepest place that has the error on its own, or else at the first place asked about.
        private void AskCodec()
        {
            var asked = sites
                .Where(site => !refusedAt.Any(at =>
                    Steps(at).StartsWith(Steps(site.Path), System.StringComparison.Ordinal)))
                .ToArray();
            var all = asked.Select(site => site.Type).ToArray();
            if (Error(all) is null) return;
            var (path, types) = asked.AsEnumerable().Reverse()
                .Select(site => (site.Path, Types: new[] { site.Type }))
                .Append((asked[0].Path, Types: all))
                .First(place => Error(place.Types) is not null);
            reasons.Add(path + ": " + Error(types));
        }

        // A path with each of its steps closed, so that one path begins another only step by step.
        private static string Steps(string path) => path.Replace("[]", ".[]").Replace("{}", ".{}") + ".";

        // The report of a [JsonConverter] the codec does not honour is left out: such a member is told as JSON text.
        private string? Error(IEnumerable<ITypeSymbol> types) =>
            JsonLiteEmitter.Plan(compilation, types, Options()).Diagnostics
                .Select(d => (d.Id, Text: d.GetMessage(CultureInfo.InvariantCulture)))
                .FirstOrDefault(d => !(d.Id == "JSONLITE004" && d.Text.Contains("[JsonConverter]")))
                .Text;

        private JsonLiteEmitOptions Options() => new()
        {
            Naming = wire.Shape.Naming == JsonKnownNamingPolicy.Unspecified
                ? JsonLiteNaming.AsDeclared
                : JsonLiteNaming.CamelCase,
            EnumStyle = wire.Shape.StringEnums ? JsonLiteEnumStyle.String : JsonLiteEnumStyle.Number,
            NameAttributes = wire.NameAttributes,
            IgnoreAttributes = wire.Ignore,
            StringEnumAttributes = wire.StringEnumAttributes,
            Adapters = JsonCodecGenerator.Adapters,
        };
    }
}
