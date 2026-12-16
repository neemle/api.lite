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
    private readonly List<string> overflows = [];
    private string root = "";
    private string site = "";
    private bool overflowed;

    internal IReadOnlyList<(INamedTypeSymbol Type, int Depth)> Types => types;

    internal IReadOnlyCollection<string> Bodies => bodies;

    internal IReadOnlyList<string> Overflows => overflows;

    internal string Root(IParameterSymbol parameter)
    {
        root = parameter.ContainingSymbol.Name + "(" + parameter.Name + ")";
        site = parameter.Name;
        overflowed = false;
        return Of(parameter.Type, 0);
    }

    internal string Member(INamedTypeSymbol owner, string name, ISymbol member, int depth)
    {
        site = owner.OriginalDefinition.Name + "." + name;
        return Of(TypeOf(member), depth + 1, member);
    }

    internal static string Identity(ITypeSymbol type) =>
        type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

    internal static ITypeSymbol TypeOf(ISymbol member) =>
        member is IFieldSymbol field ? field.Type : ((IPropertySymbol)member).Type;

    internal string Of(ITypeSymbol type, int depth, ISymbol? member = null)
    {
        var read = Opened(type);
        var target = McpEnvelopeSchema.Unwrap(read).Target;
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

    internal string? Name(ISymbol member)
    {
        if (LeftOut(member)) return null;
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
                property, owner, wire.SystemTextJson && Has(property, Included), wire.SystemTextJson),
        IFieldSymbol { IsStatic: false, DeclaredAccessibility: Accessibility.Public } field =>
            wire.SystemTextJson && (wire.Shape.IncludeFields || Has(field, Included)),
        _ => false,
    };

    private bool LeftOut(ISymbol member)
    {
        if (wire.SystemTextJson && Has(member, ExtensionData)) return true;
        if (member is IPropertySymbol property)
            return WireMembers.Ignore(property, wire.Ignore, cache) == IgnoreKind.Always;
        return member.GetAttributes().Any(a =>
            wire.Ignore.Names.Contains(cache.NameOf(a) ?? "") && a.NamedArguments.All(n => n.Value.Value is 1));
    }

    private static bool Has(ISymbol member, string attribute) =>
        member.GetAttributes().Any(a => a.ClassName() == attribute);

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

    private static bool IsAnyJson(ITypeSymbol type) =>
        type.SpecialType == SpecialType.System_Object
        || type.OriginalDefinition.ToDisplayString()
            is McpEnvelopeSchema.JsonLiteValueType or "System.Text.Json.JsonElement";

    private static string? Unopened(ITypeSymbol type) => type.OriginalDefinition.ToDisplayString() switch
    {
        "Neemle.ApiLite.Clearable<T>" or "Neemle.ApiLite.StrictNumeric<T>" => Typed("object"),
        "Neemle.ApiLite.McpFragmentValue<T>" => "",
        _ => null,
    };

    private static bool IsFieldObject(ITypeSymbol type) =>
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

    private static bool Converted(IEnumerable<AttributeData> attributes) =>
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

    private string? Stated(ITypeSymbol read, ITypeSymbol target, ISymbol? member)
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

    private static string? Scalar(ITypeSymbol type) => type switch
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

    private static ITypeSymbol? DictionaryValue(ITypeSymbol type) => Contracts(type)
        .FirstOrDefault(i => i.OriginalDefinition.ToDisplayString()
            is "System.Collections.Generic.IReadOnlyDictionary<TKey, TValue>"
                or "System.Collections.Generic.IDictionary<TKey, TValue>")
        ?.TypeArguments[1];

    private static ITypeSymbol? Item(ITypeSymbol type) =>
        type is IArrayTypeSymbol array
            ? array.ElementType
            : Contracts(type)
                .FirstOrDefault(i => i.OriginalDefinition.SpecialType
                    == SpecialType.System_Collections_Generic_IEnumerable_T)
                ?.TypeArguments[0];

    private static INamedTypeSymbol? Referable(ITypeSymbol type) =>
        type is INamedTypeSymbol { TypeKind: TypeKind.Class or TypeKind.Struct } named
        && named.ContainingNamespace.ToDisplayString().Split('.')[0] is not ("System" or "Microsoft")
            ? named
            : null;

    private string Deep(ITypeSymbol target)
    {
        if (Referable(target) is { } known && found.Contains(Identity(known))) return Reference(known, MaxDepth);
        var inner = DictionaryValue(target) ?? Item(target);
        return inner is not null || Referable(target) is not null
            ? Exceeded(inner ?? target, "more than " + MaxDepth + " levels deep")
            : "";
    }

    private string Exceeded(ITypeSymbol type, string cause)
    {
        if (overflowed) return "";
        overflowed = true;
        overflows.Add(BodyOverflow.Text(root, site, type, cause, host));
        return "";
    }

    private string Reference(ITypeSymbol type, int depth)
    {
        if (Referable(type) is not { } named) return "";
        var id = Identity(named);
        if (!found.Contains(id))
        {
            if (types.Count >= MaxTypes) return Exceeded(named, "more than " + MaxTypes + " distinct types");
            found.Add(id);
            types.Add((named, depth));
        }

        if (depth == 0) bodies.Add(id);
        return "\"$ref\":\"#/components/schemas/\u0001" + id + "\u0001\"";
    }

    private static string Typed(string type) => "\"type\":\"" + type + "\"";
}
