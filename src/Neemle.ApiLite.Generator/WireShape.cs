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
// a value (two reads of one action are equal), holds no Roslyn symbol and constructs nothing. Its values, members and
// types carry what a message table, an XML model and a contract text need (APIL-268), read by WireShapeFacts.
internal sealed record WireShape(
    EquatableArray<WireShape.Member> Bodies, EquatableArray<WireShape.Message> Requests, WireShape.Value? Result,
    EquatableArray<WireShape.Message> Results, EquatableArray<string> Reasons)
{
    internal EquatableArray<Enumeration> Enums { get; init; } = EquatableArray<Enumeration>.Empty;

    internal EquatableArray<Pin> Pins { get; init; } = EquatableArray<Pin>.Empty;

    // What a value is on the wire. Refused is a value that has no description: Reasons says why.
    internal enum Form { Scalar, Enum, Json, Object, List, Map, Refused }

    // The .NET type of a scalar, and the underlying type of an enum, which is one of the integers.
    internal enum Kind
    {
        None, Bool, SByte, Int16, Int32, Int64, Byte, UInt16, UInt32, UInt64, Single, Double, Decimal, Char, String,
        Uri, Guid, DateTime, DateTimeOffset, DateOnly, TimeOnly, TimeSpan, Bytes,
    }

    // The wrapper a member is declared with: it tells a value that was not sent from a null or an empty one.
    internal enum ThreeState { None, Optional, Clearable, StrictNumeric }

    // One thing the OpenAPI document of REST says of a member: a JSON Schema keyword and its value as JSON.
    internal sealed record Rule(string Keyword, string Value);

    // Name is the member's name in C#; JsonName is what the codec writes for its value where the enum is a string.
    internal sealed record EnumMember(string Name, string JsonName, decimal Value);

    // An enum of either side, described once. Name is the type's own name, as for a message.
    internal sealed record Enumeration(
        string Id, string Name, bool Flags, Kind Underlying, EquatableArray<EnumMember> Members);

    // The field number pinned on a route or query parameter: a body parameter and a member carry their own.
    internal sealed record Pin(string Name, int Number);

    // Type names a scalar or an enum, and for an object the Id of its message; Element is the value of a list or of a
    // map. Json is a value told as JSON text. Nullable says the declared type allows a null, Kind is a scalar's, and
    // ThreeState is the wrapper the declared type has, of an element as of a member.
    internal sealed record Value(Form Form, string Type = "", Value? Element = null, Kind Kind = Kind.None)
    {
        internal bool Nullable { get; init; }

        internal ThreeState ThreeState { get; init; }
    }

    // Defaulted: a member left out keeps a value that is not null, as REST's required members are decided. Required and
    // Rules are what the OpenAPI document states of a request member; a result has neither. Rules are of the action
    // at hand: a type that one of several actions states no rules for is to be told without them.
    internal sealed record Member(string Name, Value Value)
    {
        internal bool Defaulted { get; init; }

        internal int? Number { get; init; }

        internal int Place { get; init; }

        internal bool Required { get; init; }

        internal EquatableArray<Rule> Rules { get; init; } = EquatableArray<Rule>.Empty;
    }

    // Name is the type's own name, which the OpenAPI component of it starts from; two types may share it.
    internal sealed record Message(string Id, string Name, EquatableArray<Member> Members);

    // The operation is the reading of the same action; the settings are the ones REST's generators read the build by.
    internal static WireShape Of(
        IMethodSymbol action, Operation operation, Compilation compilation, OpenApiWireSettings wire,
        ApiLiteBindings bindings)
    {
        var settings = wire.In(compilation);
        var shared = new Sides(ValidationOptions.From(bindings).PublishExisting, [], []);
        var read = new Walk(compilation, settings, false, shared);
        var sent = action.Parameters.Zip(operation.Parameters, (symbol, told) => (Symbol: symbol, Sent: told))
            .ToArray();
        var bodies = sent.Where(x => x.Sent.Role == ParameterRole.Body)
            .Select(x => read.Body(x.Symbol, x.Sent.Name))
            .ToImmutableArray();
        var written = new Walk(compilation, settings, true, shared);
        var result = operation.Returns.Carrier == bindings.Outcome
            ? written.Site(ApiGenerator.OutcomeShape(action.ReturnType)!.TypeArguments[0], null, "result", 0)
            : null;
        var requests = read.Finish();
        var results = written.Finish();
        var pins = sent.Where(x => x.Sent.Role is ParameterRole.Route or ParameterRole.Query)
            .Select(x => (x.Sent.Name, Number: WireShapeFacts.Number(x.Symbol)))
            .Where(x => x.Number is not null)
            .Select(x => new Pin(x.Name, x.Number!.Value))
            .ToImmutableArray();
        return new WireShape(bodies, requests, result, results, [.. shared.Reasons])
        {
            Enums = [.. shared.Enums],
            Pins = pins,
        };
    }

    // What the request and the result of an action share: the setting, and what both add to.
    private sealed record Sides(bool PublishExisting, List<string> Reasons, List<Enumeration> Enums);

    // One side of an action: the request, read, or the result, written.
    private sealed class Walk(Compilation compilation, OpenApiWireSettings wire, bool written, Sides shared)
    {
        // The limit json.lite's planner puts on the parts of one closed type. A generic that nests itself with a
        // growing argument passes it, or the depth limit, and no name is spelt for a type beyond it.
        private const int MaxParts = 256;

        private const string RequiredAttribute = "Neemle.ApiLite.Validation.RequiredAttribute";

        private static readonly Value Text = new(Form.Json);

        private readonly OpenApiBodySchema rest = new(wire, compilation.Assembly);
        private readonly SeenMembersCache cache = new(wire.Ignore.PerDeclaration);
        private readonly HashSet<string> found = new(System.StringComparer.Ordinal);
        private readonly Queue<(INamedTypeSymbol Type, string Id, string Path, int Depth)> pending = new();
        private readonly List<(ITypeSymbol Type, string Path)> sites = [];
        private readonly List<string> refusedAt = [];
        private readonly RequiredMembers required = new(wire, compilation.Assembly);

        // Which messages state their rules, as OpenApiRuleReach decides it for the OpenAPI document.
        private readonly List<string> unproven = [];
        private readonly List<(string From, string To)> references = [];

        internal Member Body(IParameterSymbol parameter, string name)
        {
            var value = Site(parameter.Type, null, name, 0);
            if (!WireShapeFacts.Validated(parameter.Type, compilation.Assembly))
                unproven.AddRange(WireShapeFacts.Referenced(value));
            return new Member(name, value)
            {
                Defaulted = RequiredMembers.Defaulted(parameter, parameter.Type),
                Number = WireShapeFacts.Number(parameter),
            };
        }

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
                messages.Add(new Message(next.Id, next.Type.Name, Members(next.Type, next.Id, next.Path, next.Depth)));
            }

            if (!wire.SystemTextJson) AskCodec();
            var silent = OpenApiRuleReach.Below(unproven, references);
            return [.. messages.Select(message => silent.Contains(message.Id) ? Silent(message) : message)];
        }

        private static Message Silent(Message message) => message with
        {
            Members = [.. message.Members.Select(member => member with { Rules = EquatableArray<Rule>.Empty })],
        };

        private ImmutableArray<Member> Members(INamedTypeSymbol type, string id, string path, int depth)
        {
            var members = new List<(Member Fact, (int Depth, int Index) At)>();
            var enforced = written ? [] : ValidationGenerator.Enforced(type, compilation.Assembly);
            foreach (var (member, spelt) in written ? Written(type) : Read(type))
                if (spelt is { } name)
                {
                    var value = Site(OpenApiBodySchema.TypeOf(member), member, path + "." + name, depth);
                    // The codec orders and names by the root of an override slot; what an object holds, and what is
                    // pinned, is the most derived declaration's.
                    var exposed = written ? WireShapeFacts.Exposed(type, member) : member;
                    var fact = new Member(name, value)
                    {
                        Defaulted = required.HasDefault(type, exposed),
                        Number = WireShapeFacts.NumberOf(type, exposed, compilation.Assembly, wire.SystemTextJson),
                    };
                    members.Add((written ? fact : Stated(type, id, member, fact, enforced), Declared(member)));
                }

            return Placed(members);
        }

        private static ImmutableArray<Member> Placed(List<(Member Fact, (int Depth, int Index) At)> members)
        {
            var order = members.Select(member => member.At).OrderBy(at => at).ToList();
            return [.. members.Select(member => member.Fact with { Place = order.IndexOf(member.At) })];
        }

        private static (int Depth, int Index) Declared(ISymbol member)
        {
            var first = member;
            for (var current = member.ContainingType.BaseType; current is not null; current = current.BaseType)
                first = current.GetMembers(member.Name).FirstOrDefault(Replaceable) ?? first;
            var depth = 0;
            for (var current = first.ContainingType.BaseType; current is not null; current = current.BaseType) depth++;
            return (depth, first.ContainingType.GetMembers().IndexOf(first, 0, SymbolEqualityComparer.Default));
        }

        private static bool Replaceable(ISymbol member) =>
            member is IPropertySymbol { IsStatic: false, DeclaredAccessibility: not Accessibility.Private };

        // What the OpenAPI document states of a request member. A configured map takes no rules there, and leads to
        // no other type.
        private Member Stated(
            INamedTypeSymbol type, string id, ISymbol member, Member fact, IReadOnlyList<ValidationRule> enforced)
        {
            var demanded = member.GetAttributes().Any(a => a.ClassName() == RequiredAttribute)
                || required.Demands(type, member);
            if (member is IPropertySymbol property && ConfiguredMapContainer.Marks(property) is not null)
                return fact with { Required = demanded };
            var rules = enforced.Where(rule => rule.Member == member.Name).ToList();
            var referenced = WireShapeFacts.Referenced(fact.Value).ToArray();
            if (rules.All(rule => rule.Kind != ValidationKinds.ValidKind)) unproven.AddRange(referenced);
            references.AddRange(referenced.Select(to => (id, to)));
            return fact with { Required = demanded, Rules = WireShapeFacts.Published(rules, shared.PublishExisting) };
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
            var nullable = RequiredMembers.AllowsNull(declared) || RequiredMembers.AllowsNull(read);
            return Formed(read, target, member, path, depth) with
            {
                Nullable = nullable,
                ThreeState = WireShapeFacts.ThreeStateOf(declared),
            };
        }

        private Value Formed(ITypeSymbol read, ITypeSymbol target, ISymbol? member, string path, int depth)
        {
            if (target.TypeKind == TypeKind.TypeParameter)
                return Refuse(path, "'" + target.Name + "' is an open generic parameter");
            if (OpenApiBodySchema.IsAnyJson(target)) return Text;
            if (OpenApiBodySchema.IsFieldObject(target))
                return OpenApiBodySchema.DictionaryContract(target) is { } held
                    ? new Value(Form.Map, Element: Text with
                    {
                        Nullable = RequiredMembers.AllowsNull(held.TypeArguments[1]),
                    })
                    : Text;
            // "" is how REST publishes a value the host converts itself.
            if (rest.Stated(read, target, member) is "" || OpenApiBodySchema.Unopened(target) is not null)
                return Text;
            return Shaped(target, path, depth);
        }

        private Value Shaped(ITypeSymbol target, string path, int depth)
        {
            if (target.TypeKind == TypeKind.Enum) return Enumerated((INamedTypeSymbol)target);
            if (OpenApiBodySchema.Scalar(target) is not null)
                return new Value(
                    Form.Scalar, OpenApiBodySchema.Identity(target), Kind: WireShapeFacts.KindOf(target));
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

        private Value Enumerated(INamedTypeSymbol type)
        {
            var id = OpenApiBodySchema.Identity(type);
            if (shared.Enums.All(known => known.Id != id)) shared.Enums.Add(WireShapeFacts.Enumerated(type, id));
            return new Value(Form.Enum, id);
        }

        // A type met before is only referred to, which is what ends a type that contains itself. A generic closed
        // over a nullable reference type is another message than the same one closed over the type itself.
        private Value Reference(INamedTypeSymbol type, string path, int depth)
        {
            var id = type.WithNullableAnnotation(NullableAnnotation.NotAnnotated)
                .ToDisplayString(RequiredMembers.Annotated);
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
            shared.Reasons.Add(path + ": " + why);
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
            shared.Reasons.Add(path + ": " + Error(types));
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
