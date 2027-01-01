using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal sealed class OpenApiBodySchema(OpenApiWireSettings wire, IAssemblySymbol host)
{
    internal const int MaxDepth = McpSchemaWalk.MaxDepth;
    internal const int MaxTypes = 2_000;
    private const string Converter = "System.Text.Json.Serialization.JsonConverterAttribute";
    internal const string StringConverter = "System.Text.Json.Serialization.JsonStringEnumConverter";
    private const string Included = "System.Text.Json.Serialization.JsonIncludeAttribute";
    private const string ExtensionData = "System.Text.Json.Serialization.JsonExtensionDataAttribute";

    private static readonly string[] Wrappers =
    [
        "Neemle.ApiLite.Optional<T>", "Neemle.ApiLite.Clearable<T>", "Neemle.ApiLite.StrictNumeric<T>",
        "Neemle.ApiLite.McpFragmentValue<T>",
    ];

    private readonly SeenMembersCache cache = new(wire.Ignore.PerDeclaration);
    private readonly HashSet<string> found = new(StringComparer.Ordinal);
    private readonly HashSet<string> bodies = new(StringComparer.Ordinal);
    private readonly List<(INamedTypeSymbol Type, int Depth)> types = [];
    private readonly Dictionary<string, Overflow> raised = new(StringComparer.Ordinal);
    private readonly List<(string Root, string Id)> roots = [];
    private readonly Dictionary<string, List<string>> edges = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> reachedFrom = new(StringComparer.Ordinal);
    private string root = "";
    private string site = "";
    private string? parent;

    private sealed record Overflow(string Root, string? Owner, string Site, ITypeSymbol Type, bool Wide);

    internal IReadOnlyList<(INamedTypeSymbol Type, int Depth)> Types => types;

    internal IReadOnlyCollection<string> Bodies => bodies;

    internal IReadOnlyList<string> Overflows =>
    [
        .. roots.Select(r => r.Root).Concat(raised.Keys).Distinct()
            .Select(label => (label, hit: Raised(label))).Where(x => x.hit is not null)
            .Select(x => x.hit!.Wide
                ? BodyOverflow.Wide(x.label, x.hit.Site, x.hit.Type, host)
                : BodyOverflow.Deep(x.label, x.hit.Site, x.hit.Type, host)),
    ];

    private Overflow? Raised(string label)
    {
        if (raised.TryGetValue(label, out var own) || raised.Count == 0) return own;
        var reach = new HashSet<string>(roots.Where(r => r.Root == label).Select(r => r.Id), StringComparer.Ordinal);
        var queue = new Queue<string>(reach);
        while (queue.Count > 0)
            foreach (var next in edges.GetValueOrDefault(queue.Dequeue()) ?? [])
                if (reach.Add(next)) queue.Enqueue(next);
        return raised.Values.FirstOrDefault(o => o.Owner is not null && reach.Contains(o.Owner));
    }

    internal string Root(IParameterSymbol parameter)
    {
        var method = parameter.ContainingSymbol;
        root = method.ContainingType.ToDisplayString() + "." + method.Name + "(" + parameter.Name + ")";
        site = parameter.Name;
        parent = null;
        return Of(parameter.Type, 0);
    }

    internal string Member(INamedTypeSymbol owner, string name, ISymbol member, int depth)
    {
        site = owner.OriginalDefinition.Name + "." + name;
        parent = Identity(owner);
        root = reachedFrom[parent];
        return Of(TypeOf(member), depth + 1, member);
    }

    internal static string Identity(ITypeSymbol type) =>
        type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

    internal static ITypeSymbol TypeOf(ISymbol member) =>
        member is IFieldSymbol field ? field.Type : ((IPropertySymbol)member).Type;

    internal string Of(ITypeSymbol type, int depth, ISymbol? member = null)
    {
        var (read, target) = Opening(type);
        if (IsAnyJson(target)) return "";
        if (IsFieldObject(target)) return wire.SystemTextJson ? "" : Typed("object");
        if ((Stated(read, target, member) ?? Unopened(target)) is { } stated) return stated;
        if (Scalar(target) is { } scalar) return Typed(scalar);
        if (depth >= MaxDepth) return Deep(target);
        return Collection(target, depth) is { } collection ? collection : Reference(target, depth);
    }

    internal IEnumerable<ISymbol> Members(INamedTypeSymbol type)
    {
        var chain = new Stack<INamedTypeSymbol>();
        for (var current = type; current is not null; current = current.BaseType) chain.Push(current);
        var members = new List<ISymbol?>();
        var at = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var member in chain.SelectMany(t => t.GetMembers()))
        {
            var known = at.TryGetValue(member.Name, out var index);
            if (known && member is IPropertySymbol { IsOverride: true })
                members[index] = Reads(type, member) ? member : null;
            else if (!Reads(type, member)) continue;
            else if (known) members[index] = member;
            else
            {
                at.Add(member.Name, members.Count);
                members.Add(member);
            }
        }

        return members.OfType<ISymbol>();
    }

    internal string? Name(ISymbol member) => LeftOut(member) ? null : Spelled(member);

    // The name a member is written under, whether or not an ignore attribute leaves it out.
    internal string Spelled(ISymbol member)
    {
        var source = member is IPropertySymbol property ? WireMembers.NameSource(property, cache) : member;
        var attributes = source.GetAttributes();
        var named = wire.NameAttributes
            .SelectMany(name => attributes.Where(a => a.ClassName() == name))
            .Select(a => a.ConstructorArguments.FirstOrDefault().Value as string)
            .FirstOrDefault(text => text is not null);
        return named ?? wire.Named(source.Name);
    }

    private bool Reads(INamedTypeSymbol owner, ISymbol member) => member switch
    {
        IPropertySymbol property => WireMembers.IsRequestMember(property)
            && WireMembers.IsAssignable(
                property, owner, host, wire.SystemTextJson && Has(property, Included), wire.SystemTextJson),
        IFieldSymbol { IsStatic: false, DeclaredAccessibility: Accessibility.Public } field =>
            wire.SystemTextJson && (wire.Shape.IncludeFields || Has(field, Included)),
        _ => false,
    };

    // A member System.Text.Json writes as entries of its owner, under no name of its own.
    internal bool Flattened(ISymbol member) => wire.SystemTextJson && Has(member, ExtensionData);

    private bool LeftOut(ISymbol member)
    {
        if (Flattened(member)) return true;
        if (member is IPropertySymbol property)
            return WireMembers.Ignore(property, wire.Ignore, cache) == IgnoreKind.Always;
        return member.GetAttributes().Any(a =>
            wire.Ignore.Names.Contains(cache.NameOf(a) ?? "") && a.NamedArguments.All(n => n.Value.Value is 1));
    }

    private static bool Has(ISymbol member, string attribute) =>
        member.GetAttributes().Any(a => a.ClassName() == attribute);

    // The declared type with the wrappers of a member taken off it, and what that type is once a null is allowed for.
    internal (ITypeSymbol Read, ITypeSymbol Target) Opening(ITypeSymbol declared)
    {
        var read = Opened(declared);
        return (read, McpEnvelopeSchema.Unwrap(read).Target);
    }

    private ITypeSymbol Opened(ITypeSymbol type) =>
        McpEnvelopeSchema.Unwrap(type).Target is INamedTypeSymbol { TypeArguments.Length: 1 } wrapper
        && Wrappers.Contains(wrapper.OriginalDefinition.ToDisplayString())
        && (!wire.SystemTextJson || (wire.Shape.OwnFactory && Listed(type) is null))
            ? Opened(wrapper.TypeArguments[0])
            : type;

    private string? Listed(ITypeSymbol type) =>
        Entry(type) ?? Entry(McpEnvelopeSchema.Unwrap(type).Target);

    private string? Entry(ITypeSymbol type)
    {
        var id = Identity(type);
        return wire.Shape.Listed
            .FirstOrDefault(c => c.Type == id
                || (c.Type == OpenApiWireSettings.AnyEnum && type.TypeKind == TypeKind.Enum))
            .Form;
    }

    internal static bool IsAnyJson(ITypeSymbol type) =>
        type.SpecialType == SpecialType.System_Object
        || type.OriginalDefinition.ToDisplayString()
            is McpEnvelopeSchema.JsonLiteValueType or "System.Text.Json.JsonElement";

    internal static string? Unopened(ITypeSymbol type) => type.OriginalDefinition.ToDisplayString() switch
    {
        "Neemle.ApiLite.Clearable<T>" or "Neemle.ApiLite.StrictNumeric<T>" => Typed("object"),
        "Neemle.ApiLite.McpFragmentValue<T>" => "",
        _ => null,
    };

    internal static bool IsFieldObject(ITypeSymbol type) =>
        type.OriginalDefinition.ToDisplayString()
            is McpEnvelopeSchema.ConfiguredFieldMapType or "Neemle.ApiLite.FieldObjectValue";

    private IReadOnlyList<AttributeData> Attributes(ISymbol? member)
    {
        var attributes = new List<AttributeData>();
        for (var current = member; current is not null; current = ((IPropertySymbol)current).OverriddenProperty)
        {
            attributes.AddRange(current.GetAttributes());
            if (cache.PerDeclaration) break;
        }

        return attributes;
    }

    private static bool IsStringConverter(AttributeData attribute) =>
        attribute.ClassName() == Converter
        && attribute.ConstructorArguments.FirstOrDefault().Value is INamedTypeSymbol converter
        && converter.OriginalDefinition.ToDisplayString()
            is StringConverter or StringConverter + "<TEnum>";

    internal static bool Converted(IEnumerable<AttributeData> attributes) =>
        attributes.Any(a => a.ClassName() == Converter && !IsStringConverter(a));

    private static bool Numbers(ITypeSymbol type, IEnumerable<AttributeData> attributes) =>
        attributes.Any(a => a.ClassName() == Converter
            && a.ConstructorArguments.FirstOrDefault().Value
                is INamedTypeSymbol { TypeArguments: [var numbered] } converter
            && converter.OriginalDefinition.ToDisplayString() == OpenApiWireSettings.NumberConverter
            && SymbolEqualityComparer.Default.Equals(numbered, type));

    private bool Marked(IEnumerable<AttributeData> attributes) =>
        attributes.Any(a => IsStringConverter(a) || wire.StringEnumAttributes.Contains(a.ClassName() ?? ""));

    private bool MarkedEnum(ISymbol? member, IReadOnlyList<AttributeData> declared) =>
        member is not null && McpEnvelopeSchema.Unwrap(TypeOf(member)).Target.TypeKind == TypeKind.Enum
        && Marked(declared);

    internal string? Stated(ITypeSymbol read, ITypeSymbol target, ISymbol? member)
    {
        var declared = Attributes(member);
        if (Converted(declared))
            return Numbers(McpEnvelopeSchema.Unwrap(TypeOf(member!)).Target, declared) ? Typed("integer") : "";
        if (MarkedEnum(member, declared)) return Typed("string");
        if (Listed(read) is { } form) return form.Length == 0 ? "" : Typed(form);
        return OfType(target);
    }

    private string? OfType(ITypeSymbol type)
    {
        var own = type.GetAttributes();
        var numbered = Numbers(type, own);
        if (Converted(own) && !numbered) return "";
        if (type.TypeKind != TypeKind.Enum) return null;
        var names = wire.Shape.StringEnums || Marked(own);
        return Typed(names && !(numbered && wire.SystemTextJson) ? "string" : "integer");
    }

    internal static string? Scalar(ITypeSymbol type) => type switch
    {
        IArrayTypeSymbol { ElementType.SpecialType: SpecialType.System_Byte } => "string",
        _ => type.SpecialType switch
        {
            SpecialType.System_Boolean => "boolean",
            >= SpecialType.System_SByte and <= SpecialType.System_UInt64 => "integer",
            SpecialType.System_Decimal or SpecialType.System_Single or SpecialType.System_Double => "number",
            SpecialType.System_String or SpecialType.System_Char or SpecialType.System_DateTime => "string",
            _ => type.OriginalDefinition.ToDisplayString()
                is "System.Guid" or "System.DateTimeOffset" or "System.DateOnly" or "System.TimeOnly"
                    or "System.TimeSpan" or "System.Uri"
                        ? "string"
                        : null,
        },
    };

    private string? Collection(ITypeSymbol type, int depth)
    {
        if (DictionaryValue(type) is { } value)
            return Typed("object") + ",\"additionalProperties\":{" + Of(value, depth + 1) + "}";
        return Item(type) is { } item ? Typed("array") + ",\"items\":{" + Of(item, depth + 1) + "}" : null;
    }

    private static IEnumerable<INamedTypeSymbol> Contracts(ITypeSymbol type) =>
        type is INamedTypeSymbol named ? named.AllInterfaces.Concat([named]) : type.AllInterfaces;

    internal static INamedTypeSymbol? DictionaryContract(ITypeSymbol type) => Contracts(type)
        .FirstOrDefault(i => i.OriginalDefinition.ToDisplayString()
            is "System.Collections.Generic.IReadOnlyDictionary<TKey, TValue>"
                or "System.Collections.Generic.IDictionary<TKey, TValue>");

    internal static ITypeSymbol? DictionaryValue(ITypeSymbol type) => DictionaryContract(type)?.TypeArguments[1];

    internal static ITypeSymbol? Item(ITypeSymbol type) =>
        type is IArrayTypeSymbol array
            ? array.ElementType
            : Contracts(type)
                .FirstOrDefault(i => i.OriginalDefinition.SpecialType
                    == SpecialType.System_Collections_Generic_IEnumerable_T)
                ?.TypeArguments[0];

    internal static INamedTypeSymbol? Referable(ITypeSymbol type) =>
        type is INamedTypeSymbol { TypeKind: TypeKind.Class or TypeKind.Struct } named
        && named.ContainingNamespace.ToDisplayString().Split('.')[0] is not ("System" or "Microsoft")
            ? named
            : null;

    private string Deep(ITypeSymbol target)
    {
        if (Referable(target) is { } known && found.Contains(Identity(known))) return Reference(known, MaxDepth);
        var inner = DictionaryValue(target) ?? Item(target);
        return inner is not null || Referable(target) is not null
            ? Exceeded(inner ?? target, false)
            : "";
    }

    private string Exceeded(ITypeSymbol type, bool wide)
    {
        raised.TryAdd(root, new Overflow(root, parent, site, type, wide));
        return "";
    }

    private string Reference(ITypeSymbol type, int depth)
    {
        if (Referable(type) is not { } named) return "";
        var id = Identity(named);
        if (!found.Contains(id))
        {
            if (types.Count >= MaxTypes) return Exceeded(named, true);
            found.Add(id);
            reachedFrom[id] = root;
            types.Add((named, depth));
        }

        if (parent is not null) AddEdge(parent, id);
        if (depth == 0)
        {
            bodies.Add(id);
            roots.Add((root, id));
        }

        return "\"$ref\":\"#/components/schemas/\u0001" + id + "\u0001\"";
    }

    private void AddEdge(string from, string to)
    {
        if (!edges.TryGetValue(from, out var targets)) edges[from] = targets = [];
        targets.Add(to);
    }

    private static string Typed(string type) => "\"type\":\"" + type + "\"";
}
