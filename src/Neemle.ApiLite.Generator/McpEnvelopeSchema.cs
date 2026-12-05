using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Neemle.ApiLite.Generator;

internal static partial class McpEnvelopeSchema
{
    internal const string EnvelopeAttribute = "Neemle.ApiLite.McpEnvelopeAttribute";
    internal const string ProseAttribute = "Neemle.ApiLite.McpSchemaProseAttribute";
    internal const string FragmentAttribute = "Neemle.ApiLite.McpSchemaFragmentAttribute";
    internal const string ConstAttribute = "Neemle.ApiLite.McpSchemaConstAttribute";

    private const string IgnoreAttribute = "System.Text.Json.Serialization.JsonIgnoreAttribute";
    private const string WireIgnoreAttribute = "Neemle.ApiLite.WireIgnoreAttribute";
    internal const string FragmentValueType = "Neemle.ApiLite.McpFragmentValue<T>";
    private const string NameAttribute = "System.Text.Json.Serialization.JsonPropertyNameAttribute";
    private static readonly ImmutableArray<string> IgnoreAttributes =
        ["Neemle.JsonLite.JsonLiteIgnoreAttribute", IgnoreAttribute, WireIgnoreAttribute];
    private static readonly string[] NameAttributes = ["Neemle.JsonLite.JsonLiteNameAttribute", NameAttribute];
    internal const string JsonLiteValueType = "Neemle.JsonLite.JsonLiteValue";

    private const string ObjectType = "\"object\"";
    private const string NullableObjectType = "[\"object\",\"null\"]";

    internal static bool IsEnvelope(ITypeSymbol type) =>
        type.GetAttributes().Any(x => x.AttributeClass?.ToDisplayString() == EnvelopeAttribute);

    internal static string? Build(
        Compilation c, Dictionary<SyntaxTree, SemanticModel> models, string mapProse, INamedTypeSymbol envelope, out string error)
    {
        error = "";
        var sb = new StringBuilder();
        var seen = new McpSchemaWalk();
        // The first walk counts the places that reach each record; the second writes the schema
        // (McpEnvelopeSchema.Definitions.cs, McpSchemaWalk).
        if (!Object(c, models, mapProse, envelope, ObjectType, seen, sb, out error)) return null;
        seen.StartEmitting();
        sb.Clear();
        if (!Object(c, models, mapProse, envelope, ObjectType, seen, sb, out error)) return null;
        sb.Append(seen.Definitions());
        // The root node carries the type's own [McpSchemaProse] exactly as Leaf does for a nested record's node.
        return Prose(envelope) is { } prose ? "\"description\":" + Json(prose) + "," + sb : sb.ToString();
    }

    private static bool Object(
        Compilation c, Dictionary<SyntaxTree, SemanticModel> models, string mapProse,
        INamedTypeSymbol type, string typeToken, McpSchemaWalk seen, StringBuilder sb, out string error)
    {
        error = "";
        if (seen.Stack.Any(x => SymbolEqualityComparer.Default.Equals(x, type)))
        {
            error = $"{type.ToDisplayString()} contains itself. A JSON Schema generated from a cyclic record would "
                + "never terminate, and a depth limit would publish a contract that silently stops describing the "
                + "value at some arbitrary level";
            return false;
        }
        seen.Stack.Add(type);
        try
        {
            var required = new List<string>();
            var properties = new List<string>();

            foreach (var p in Serializable(type))
            {
                var (skipped, optional) = Ignoring(p);
                if (skipped) continue;

                var name = Name(p);
                if (!optional) required.Add(name);

                var body = new StringBuilder();
                if (!Describe(c, models, mapProse, p, seen, body, out error)) return false;
                properties.Add($"{Json(name)}:{{{body}}}");
            }

            if (properties.Count == 0)
            {
                error = $"{type.ToDisplayString()} has no serializable public properties, so the emitted schema would "
                    + "describe an object with no keys while the serializer writes one with keys";
                return false;
            }

            // A definition under $defs states no type: each place that references it states its own.
            if (typeToken.Length > 0) sb.Append("\"type\":").Append(typeToken).Append(',');
            sb.Append("\"required\":[")
              .Append(string.Join(",", required.Select(Json)))
              .Append("],\"properties\":{")
              .Append(string.Join(",", properties))
              .Append('}');
            return true;
        }
        finally
        {
            seen.Stack.RemoveAt(seen.Stack.Count - 1);
        }
    }

    private static bool Describe(
        Compilation c, Dictionary<SyntaxTree, SemanticModel> models, string mapProse,
        IPropertySymbol p, McpSchemaWalk seen, StringBuilder sb, out string error) =>
        ConfiguredMapContainer.Marks(p) is { } shaped
            ? DeclaredNotExpanded(shaped, mapProse, sb, out error)
            : Declared(p) is { } fragment
                ? Hatch(c, models, mapProse, p, fragment, seen, sb, out error)
                : Derive(c, models, mapProse, p, seen, sb, out error);

    private static bool DeclaredNotExpanded(
        ConfiguredMapContainer.Verdict shaped, string mapProse, StringBuilder sb, out string error)
    {
        var name = Name(shaped.Property);
        if (!ConfiguredMapContainer.Alone(shaped, name, out error)) return false;
        if (!ConfiguredMapContainer.Declarable(shaped, name, out error)) return false;

        sb.Append(ConfiguredMapContainer.Node(shaped, true, mapProse));
        return true;
    }

    private static bool Derive(
        Compilation c, Dictionary<SyntaxTree, SemanticModel> models, string mapProse,
        IPropertySymbol p, McpSchemaWalk seen, StringBuilder sb, out string error)
    {
        if (IsFragmentValue(p.Type))
        {
            error = $"'{Name(p)}' is {p.Type.ToDisplayString()}, whose schema is the one stated on the property: declare it "
                + "with [McpSchemaFragment]. An McpFragmentValue exists for a value the declared schema describes and the "
                + "type would not, so there is nothing to derive";
            return false;
        }
        var (target, nullable) = Unwrap(p.Type);
        return Shape(
            c, models, mapProse, target, nullable, Constant(c, models, p), Description(p), Name(p), seen, sb, out error);
    }

    private static bool Shape(
        Compilation c, Dictionary<SyntaxTree, SemanticModel> models, string mapProse,
        ITypeSymbol target, bool nullable, string? constant, string? description, string where,
        McpSchemaWalk seen, StringBuilder sb, out string error)
    {
        error = "";

        if (target.OriginalDefinition.ToDisplayString() == JsonLiteValueType)
        {
            if (description is { } any) sb.Append("\"description\":").Append(Json(any));
            return true;
        }

        if (Element(target) is { } element)
        {
            sb.Append("\"type\":").Append(nullable ? "[\"array\",\"null\"]" : "\"array\"");
            if (description is { } listed) sb.Append(",\"description\":").Append(Json(listed));
            sb.Append(",\"items\":{");
            var (item, itemNullable) = Unwrap(element);
            if (!Shape(c, models, mapProse, item, itemNullable, null, null, where + "[]", seen, sb, out error)) return false;
            sb.Append('}');
            return true;
        }

        if (MapValue(target) is { } mapped)
        {
            sb.Append("\"type\":").Append(nullable ? NullableObjectType : ObjectType);
            if (description is { } keyed) sb.Append(",\"description\":").Append(Json(keyed));
            sb.Append(",\"additionalProperties\":{");
            var (value, valueNullable) = Unwrap(mapped);
            if (!Shape(c, models, mapProse, value, valueNullable, null, null, where + "[key]", seen, sb, out error)) return false;
            sb.Append('}');
            return true;
        }

        return Leaf(c, models, mapProse, target, nullable, constant, description, where, seen, sb, out error);
    }

    private static bool Hatch(
        Compilation c, Dictionary<SyntaxTree, SemanticModel> models, string mapProse,
        IPropertySymbol p, string fragment, McpSchemaWalk seen, StringBuilder sb, out string error)
    {
        error = "";
        var name = Name(p);

        if (!IsFragmentValue(p.Type) && !IsAnyJsonValue(p.Type) && Derivable(c, models, mapProse, p, seen))
        {
            error = $"'{name}' carries [McpSchemaFragment], but this generator CAN derive a schema from "
                + $"{p.Type.ToDisplayString()}. The escape hatch exists for a value whose shape the generator "
                + "cannot know, and over a derivable type it is a second statement of the same shape that nothing "
                + "keeps in step with the first — delete the fragment and let the type speak, or change the type "
                + "if the derived shape is the wrong one";
            return false;
        }

        if (Constant(c, models, p) is not null)
        {
            error = $"'{name}' carries [McpSchemaFragment] AND states a constant, either as a literal expression "
                + "body or with [McpSchemaConst]. Those are two statements about one property and the fragment "
                + "would silently win — put the literal inside the fragment as a \"const\", or drop the fragment";
            return false;
        }

        if (!Minify(fragment, out var body, out var why))
        {
            error = $"'{name}' carries an [McpSchemaFragment] this generator will not publish: {why}. The fragment "
                + "is emitted verbatim into the tools/list outputSchema, so one this generator cannot read is one "
                + "no reader could rely on";
            return false;
        }

        sb.Append(body);
        Prose(p, sb);
        return true;
    }

    private static bool Leaf(
        Compilation c, Dictionary<SyntaxTree, SemanticModel> models, string mapProse,
        ITypeSymbol target, bool nullable, string? constant, string? description, string where,
        McpSchemaWalk seen, StringBuilder sb, out string error)
    {
        error = "";

        if (Scalar(target) is { } scalar)
        {
            sb.Append("\"type\":")
              .Append(nullable ? $"[{Json(scalar.Type)},\"null\"]" : Json(scalar.Type));
            if (scalar.Format is { } format) sb.Append(",\"format\":").Append(Json(format));
            if (constant is { } literal) sb.Append(",\"const\":").Append(literal);
            if (description is { } text) sb.Append(",\"description\":").Append(Json(text));
            return true;
        }

        if (target is not INamedTypeSymbol nested
            || nested.TypeKind is not (TypeKind.Class or TypeKind.Struct)
            || !Declaring(c, nested))
        {
            error = $"'{where}' is {target.ToDisplayString()}, which is not a type this generator can express as "
                + "JSON Schema. It is neither a scalar with a JSON counterpart (bool, the integral and "
                + "floating-point types, string, Guid, DateTime, DateTimeOffset), nor a record declared in source "
                + "whose properties can be recursed, nor a collection or string-keyed dictionary whose element or "
                + "value is itself one of those — that walk applies again at every depth, so nesting is never the "
                + "reason a shape cannot be derived. When the value genuinely has no shape this generator could "
                + "know — an arbitrary JSON blob, whose type carries no members to descend into — state its schema "
                + "once by hand with [McpSchemaFragment] on the property; leaving it undeclared is refused rather "
                + "than guessed";
            return false;
        }

        if (constant is not null)
        {
            error = $"'{where}' carries a const literal, which only a scalar property can; "
                + $"{nested.ToDisplayString()} is an object";
            return false;
        }

        var declared = Prose(nested);
        if (description is not null && declared is not null)
        {
            error = $"'{where}' carries [McpSchemaProse] AND so does {nested.ToDisplayString()}. Both land on the "
                + "SAME schema node, so one would silently win. Prose on the PROPERTY describes this use of the "
                + "type and prose on the TYPE describes the type wherever it appears — a collection property can "
                + "carry both, because they describe the array and its element, but a direct nested record has "
                + "only one node to describe. Keep one";
            return false;
        }

        var context = new McpSchemaContext(c, models, mapProse, seen);
        if (!Body(context, nested, nullable ? NullableObjectType : ObjectType, out var body, out error)) return false;
        if ((description ?? declared) is { } prose) sb.Append("\"description\":").Append(Json(prose)).Append(',');
        sb.Append(body);
        return true;
    }

    // The schema of a record as text, for the walk that writes it somewhere other than in place
    // (McpEnvelopeSchema.Definitions.cs, McpSchemaWalk).
    private static bool Whole(
        McpSchemaContext x, INamedTypeSymbol type, string typeToken, out string text, out string error)
    {
        var sb = new StringBuilder();
        var written = Object(x.Compilation, x.Models, x.MapProse, type, typeToken, x.Walk, sb, out error);
        text = sb.ToString();
        return written;
    }

    // Whether a schema can be derived from the property's type, asked without keeping anything of the answer: the walk
    // neither counts a place nor defines a record while it asks.
    private static bool Derivable(
        Compilation c, Dictionary<SyntaxTree, SemanticModel> models, string mapProse,
        IPropertySymbol p, McpSchemaWalk walk)
    {
        walk.Probing++;
        try
        {
            return Derive(c, models, mapProse, p, walk, new StringBuilder(), out _);
        }
        finally
        {
            walk.Probing--;
        }
    }

    private static bool Declaring(Compilation c, INamedTypeSymbol type)
    {
        if (type.DeclaringSyntaxReferences.Length > 0) return true;
        if (type.ContainingAssembly is not { } assembly) return false;
        if (c.GetTypeByMetadataName(EnvelopeAttribute)?.ContainingAssembly is not { } carrier) return false;
        if (SymbolEqualityComparer.Default.Equals(assembly, carrier)) return true;
        return assembly.Modules.Any(m => m.ReferencedAssemblies.Any(r => r.Name == carrier.Name));
    }

    private static IEnumerable<IPropertySymbol> Serializable(INamedTypeSymbol type) =>
        type.GetMembers().OfType<IPropertySymbol>().Where(p =>
            !p.IsStatic
            && p.DeclaredAccessibility == Accessibility.Public
            && p.GetMethod is not null
            && p.Parameters.Length == 0);

    // The first ignore attribute in precedence order decides: json.lite's own, then System.Text.Json's, then WireIgnore, the
    // order the codec reads them in. A condition is a named argument or, on json.lite's, a constructor argument.
    private static (bool Skipped, bool Optional) Ignoring(IPropertySymbol p) => Ignoring(p, IgnoreAttributes);

    // The same decision over a given list of ignore attribute names, in precedence order. The list is matched by
    // metadata name, as the codec matches it. The condition values stay the numeric ones of System.Text.Json's
    // JsonIgnoreCondition, which WireIgnoreCondition and json.lite's own enum share; SeenMembers resolves a configured
    // attribute's condition by the enum field name instead.
    internal static (bool Skipped, bool Optional) Ignoring(IPropertySymbol p, ImmutableArray<string> names)
    {
        if (First(p, names) is not { } ignore)
            return (false, false);

        var condition = ignore.NamedArguments.FirstOrDefault(n => n.Key == "Condition").Value.Value
            ?? (ignore.ConstructorArguments.Length == 1 && ignore.ConstructorArguments[0].Kind == TypedConstantKind.Enum
                ? ignore.ConstructorArguments[0].Value
                : null);
        return condition switch
        {
            null => (true, false),
            1 => (true, false),
            2 => (false, true),
            3 => (false, true),
            _ => (false, false),
        };
    }

    private static string Name(IPropertySymbol p) =>
        First(p, NameAttributes)
            is { ConstructorArguments.Length: > 0 } named && named.ConstructorArguments[0].Value is string spelt
            ? spelt
            : Camel(p.Name);

    private static AttributeData? First(IPropertySymbol p, IEnumerable<string> names)
    {
        foreach (var name in names)
        {
            var found = p.GetAttributes()
                .FirstOrDefault(x => x.AttributeClass is { } c && BodyGraph.MetadataName(c) == name);
            if (found is not null) return found;
        }
        return null;
    }

    private static string? Prose(ITypeSymbol type) =>
        type.GetAttributes().FirstOrDefault(x => x.AttributeClass?.ToDisplayString() == ProseAttribute)
            is { ConstructorArguments.Length: > 0 } prose
            ? prose.ConstructorArguments[0].Value as string
            : null;

    private static string? Description(IPropertySymbol p) =>
        p.GetAttributes().FirstOrDefault(x => x.AttributeClass?.ToDisplayString() == ProseAttribute)
            is { ConstructorArguments.Length: > 0 } prose
            ? prose.ConstructorArguments[0].Value as string
            : null;

    private static string? Declared(IPropertySymbol p) =>
        p.GetAttributes().FirstOrDefault(x => x.AttributeClass?.ToDisplayString() == FragmentAttribute)
            is { ConstructorArguments.Length: > 0 } fragment
            ? fragment.ConstructorArguments[0].Value as string ?? ""
            : null;

    private static void Prose(IPropertySymbol p, StringBuilder sb)
    {
        if (Description(p) is { } text) sb.Append(",\"description\":").Append(Json(text));
    }

    private static string? Constant(
        Compilation c, Dictionary<SyntaxTree, SemanticModel> models, IPropertySymbol p) =>
        Stated(p) ?? Written(c, models, p);

    private static string? Stated(IPropertySymbol p) =>
        p.GetAttributes().FirstOrDefault(x => x.AttributeClass?.ToDisplayString() == ConstAttribute)
            is { ConstructorArguments.Length: > 0 } stated
            ? Literal(stated.ConstructorArguments[0].Value)
            : null;

    private static string? Written(
        Compilation c, Dictionary<SyntaxTree, SemanticModel> models, IPropertySymbol p)
    {
        if (p.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax()
            is not PropertyDeclarationSyntax { ExpressionBody.Expression: LiteralExpressionSyntax literal })
            return null;

        if (!models.TryGetValue(literal.SyntaxTree, out var model))
            models[literal.SyntaxTree] = model = c.GetSemanticModel(literal.SyntaxTree);

        var value = model.GetConstantValue(literal);
        return value.HasValue ? Literal(value.Value) : null;
    }

    private static string? Literal(object? value) => value switch
    {
        null => null,
        string text => Json(text),
        bool flag => flag ? "true" : "false",
        _ => System.Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture),
    };

    internal static string? Disagreement(
        SemanticModel model, ISymbol target, IEnumerable<AttributeData> attributes, SyntaxNode node)
    {
        if (target is not IPropertySymbol p) return null;
        if (attributes.FirstOrDefault(x => x.AttributeClass?.ToDisplayString() == ConstAttribute)
            is not { ConstructorArguments.Length: > 0 } stated)
            return null;
        if (node is not PropertyDeclarationSyntax { ExpressionBody.Expression: { } body }) return null;

        var written = model.GetConstantValue(body);
        if (!written.HasValue) return null;
        if (Equals(written.Value, stated.ConstructorArguments[0].Value)) return null;

        return $"{p.ContainingType?.ToDisplayString()}.{p.Name} carries [McpSchemaConst("
            + $"{Show(stated.ConstructorArguments[0].Value)}) and returns {Show(written.Value)}. Those are two "
            + "statements of one discriminator and only the attribute survives into metadata, so a host compiling "
            + "against this assembly would PUBLISH the attribute's value while the serializer writes the "
            + "property's — a schema and a payload that disagree, with nothing downstream able to see it. Declare "
            + "the value once as a const and reference it from both: [McpSchemaConst(TypeName)] public string "
            + "Type => TypeName;";
    }

    private static string Show(object? value) => value switch
    {
        null => "null",
        string text => Json(text),
        bool flag => flag ? "true" : "false",
        _ => System.Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? "",
    };

    private static bool IsFragmentValue(ITypeSymbol type) =>
        Unwrap(type).Target.OriginalDefinition.ToDisplayString() == FragmentValueType;

    // A JsonLiteValue holds JSON of any shape, so the schema derived for it is the empty one; a fragment on such a
    // member narrows it to the shapes the value can take, which is not a second statement of a derivable shape.
    private static bool IsAnyJsonValue(ITypeSymbol type) =>
        Unwrap(type).Target.OriginalDefinition.ToDisplayString() == JsonLiteValueType;

    internal static (ITypeSymbol Target, bool Nullable) Unwrap(ITypeSymbol type)
    {
        if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } value)
            return (value.TypeArguments[0], true);
        return (type, type.IsReferenceType && type.NullableAnnotation == NullableAnnotation.Annotated);
    }

    internal static ITypeSymbol? Element(ITypeSymbol type)
    {
        if (type.SpecialType == SpecialType.System_String) return null;
        if (type is IArrayTypeSymbol array) return array.ElementType;
        if (type is not INamedTypeSymbol { TypeArguments.Length: 1 } generic) return null;
        return generic.OriginalDefinition.ToDisplayString() switch
        {
            "System.Collections.Generic.IEnumerable<T>" => generic.TypeArguments[0],
            "System.Collections.Generic.ICollection<T>" => generic.TypeArguments[0],
            "System.Collections.Generic.IReadOnlyCollection<T>" => generic.TypeArguments[0],
            "System.Collections.Generic.IReadOnlyList<T>" => generic.TypeArguments[0],
            "System.Collections.Generic.IList<T>" => generic.TypeArguments[0],
            "System.Collections.Generic.List<T>" => generic.TypeArguments[0],
            _ => null,
        };
    }

    internal const string ConfiguredFieldMapType = "Neemle.ApiLite.ConfiguredFieldMap";

    internal static ITypeSymbol? MapValue(ITypeSymbol type)
    {
        if (type is INamedTypeSymbol { TypeArguments.Length: 0 } plain && plain.OriginalDefinition.ToDisplayString() == ConfiguredFieldMapType)
            return plain.AllInterfaces.FirstOrDefault(i => i.OriginalDefinition.MetadataName == "IReadOnlyDictionary`2")?.TypeArguments[1];
        if (type is not INamedTypeSymbol { TypeArguments.Length: 2 } generic) return null;
        if (generic.TypeArguments[0].SpecialType != SpecialType.System_String) return null;
        if (generic.OriginalDefinition.ContainingNamespace?.ToDisplayString() != "System.Collections.Generic")
            return null;
        return generic.OriginalDefinition.MetadataName switch
        {
            "IReadOnlyDictionary`2" => generic.TypeArguments[1],
            "IDictionary`2" => generic.TypeArguments[1],
            "Dictionary`2" => generic.TypeArguments[1],
            "SortedDictionary`2" => generic.TypeArguments[1],
            _ => null,
        };
    }

    internal static (string Type, string? Format)? Scalar(ITypeSymbol type) =>
        type.TypeKind == TypeKind.Enum
            ? null
            : type.OriginalDefinition.ToDisplayString() switch
            {
                "bool" => ("boolean", null),
                "byte" or "sbyte" or "short" or "ushort" or "int" or "uint" or "long" or "ulong" => ("integer", null),
                "float" or "double" or "decimal" => ("number", null),
                "string" => ("string", null),
                "System.Guid" => ("string", "uuid"),
                "System.DateTime" or "System.DateTimeOffset" => ("string", "date-time"),
                _ => ((string, string?)?)null,
            };

    private static bool Minify(string raw, out string minified, out string why)
    {
        minified = "";
        why = "";
        var sb = new StringBuilder();
        var keys = new List<string>();
        var i = 0;

        Space(raw, ref i);
        if (i >= raw.Length || raw[i] != '{')
        {
            why = "it is not a JSON object. A fragment states one property's schema, so it is written as '{ ... }'";
            return false;
        }

        if (!Scan(raw, ref i, sb, keys, 0, out why)) return false;

        Space(raw, ref i);
        if (i != raw.Length)
        {
            why = "it carries text after the closing brace";
            return false;
        }

        if (keys.Count == 0)
        {
            why = "it is the empty object, which constrains nothing a reader could check";
            return false;
        }

        if (keys.Contains("description"))
        {
            why = "it declares its own \"description\". Prose belongs on [McpSchemaProse], so that every "
                + "description in a published schema is written in one place";
            return false;
        }

        minified = sb.ToString(1, sb.Length - 2);
        return true;
    }

    private static bool Scan(string raw, ref int i, StringBuilder sb, List<string> keys, int depth, out string why)
    {
        why = "";
        Space(raw, ref i);
        if (i >= raw.Length)
        {
            why = "it ends where a value was expected";
            return false;
        }

        if (raw[i] == '{')
        {
            sb.Append('{');
            i++;
            Space(raw, ref i);
            if (i < raw.Length && raw[i] == '}')
            {
                sb.Append('}');
                i++;
                return true;
            }
            while (true)
            {
                Space(raw, ref i);
                if (i >= raw.Length || raw[i] != '"')
                {
                    why = "a member name is not a quoted string";
                    return false;
                }
                if (!Text(raw, ref i, sb, out var key, out why)) return false;
                if (depth == 0) keys.Add(key);
                Space(raw, ref i);
                if (i >= raw.Length || raw[i] != ':')
                {
                    why = $"member \"{key}\" has no ':' after its name";
                    return false;
                }
                sb.Append(':');
                i++;
                if (!Scan(raw, ref i, sb, keys, depth + 1, out why)) return false;
                Space(raw, ref i);
                if (i < raw.Length && raw[i] == ',')
                {
                    sb.Append(',');
                    i++;
                    continue;
                }
                if (i < raw.Length && raw[i] == '}')
                {
                    sb.Append('}');
                    i++;
                    return true;
                }
                why = "an object is never closed";
                return false;
            }
        }

        if (raw[i] == '[')
        {
            sb.Append('[');
            i++;
            Space(raw, ref i);
            if (i < raw.Length && raw[i] == ']')
            {
                sb.Append(']');
                i++;
                return true;
            }
            while (true)
            {
                if (!Scan(raw, ref i, sb, keys, depth + 1, out why)) return false;
                Space(raw, ref i);
                if (i < raw.Length && raw[i] == ',')
                {
                    sb.Append(',');
                    i++;
                    continue;
                }
                if (i < raw.Length && raw[i] == ']')
                {
                    sb.Append(']');
                    i++;
                    return true;
                }
                why = "an array is never closed";
                return false;
            }
        }

        if (raw[i] == '"') return Text(raw, ref i, sb, out _, out why);

        foreach (var literal in Literals)
            if (string.CompareOrdinal(raw, i, literal, 0, literal.Length) == 0)
            {
                sb.Append(literal);
                i += literal.Length;
                return true;
            }

        return Number(raw, ref i, sb, out why);
    }

    private static readonly string[] Literals = { "true", "false", "null" };

    private static bool Text(string raw, ref int i, StringBuilder sb, out string value, out string why)
    {
        value = "";
        why = "";
        var start = i;
        var inner = new StringBuilder();
        i++;
        while (i < raw.Length && raw[i] != '"')
        {
            if (raw[i] == '\\')
            {
                if (i + 1 >= raw.Length)
                {
                    why = "a string literal ends on a backslash";
                    return false;
                }
                inner.Append(raw[i]).Append(raw[i + 1]);
                i += 2;
                continue;
            }
            inner.Append(raw[i]);
            i++;
        }
        if (i >= raw.Length)
        {
            why = "a string literal is never closed";
            return false;
        }
        i++;
        value = inner.ToString();
        sb.Append(raw, start, i - start);
        return true;
    }

    private static bool Number(string raw, ref int i, StringBuilder sb, out string why)
    {
        why = "";
        var start = i;
        if (raw[i] == '-') i++;
        var digits = 0;
        while (i < raw.Length && raw[i] >= '0' && raw[i] <= '9')
        {
            i++;
            digits++;
        }
        if (i < raw.Length && raw[i] == '.')
        {
            i++;
            while (i < raw.Length && raw[i] >= '0' && raw[i] <= '9')
            {
                i++;
                digits++;
            }
        }
        if (digits == 0)
        {
            why = $"'{raw[start]}' begins no JSON value this generator recognises";
            return false;
        }
        if (i < raw.Length && (raw[i] == 'e' || raw[i] == 'E'))
        {
            i++;
            if (i < raw.Length && (raw[i] == '-' || raw[i] == '+')) i++;
            var exponent = 0;
            while (i < raw.Length && raw[i] >= '0' && raw[i] <= '9')
            {
                i++;
                exponent++;
            }
            if (exponent == 0)
            {
                why = "a number's exponent has no digits";
                return false;
            }
        }
        sb.Append(raw, start, i - start);
        return true;
    }

    private static void Space(string raw, ref int i)
    {
        while (i < raw.Length && (raw[i] == ' ' || raw[i] == '\t' || raw[i] == '\n' || raw[i] == '\r')) i++;
    }

    private static string Camel(string name) =>
        name.Length == 0 ? name : char.ToLowerInvariant(name[0]) + name.Substring(1);

    internal static string Json(string value)
    {
        var sb = new StringBuilder("\"");
        foreach (var ch in value)
            switch (ch)
            {
                case '\\': sb.Append("\\\\"); break;
                case '"': sb.Append("\\\""); break;
                case '\b': sb.Append("\\b"); break;
                case '\f': sb.Append("\\f"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                default:
                    if (ch < ' ') sb.Append("\\u").Append(((int)ch).ToString("x4"));
                    else sb.Append(ch);
                    break;
            }
        return sb.Append('"').ToString();
    }
}
