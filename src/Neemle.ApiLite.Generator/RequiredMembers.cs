using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Neemle.ApiLite.Generator;

// The members a request body must carry, as a constant the endpoint hands to RequiredBody: a JSON array of nodes, the
// first the body itself. An object node maps a wire name to [flags, child]; a collection or dictionary node is
// [flags, child] for its elements. A child of -1 is a value nothing is asked of.
internal sealed class RequiredMembers
{
    private const int Present = 1;
    private const int NotNull = 2;
    // Deeper than the JSON reader goes, so an expanding generic type ends here.
    private const int MaxDepth = 64;

    private static readonly string[] Marks =
    [
        "System.Text.Json.Serialization.JsonRequiredAttribute", "Neemle.JsonLite.JsonLiteRequiredAttribute",
    ];

    private static readonly SymbolDisplayFormat Annotated = SymbolDisplayFormat.FullyQualifiedFormat
        .AddMiscellaneousOptions(SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

    private readonly OpenApiWireSettings wire;
    private readonly IAssemblySymbol host;
    private readonly OpenApiBodySchema codec;
    private readonly List<string> nodes = [];
    private readonly Dictionary<string, int> known = new(System.StringComparer.Ordinal);
    private bool asks;

    private RequiredMembers(OpenApiWireSettings wire, IAssemblySymbol host)
    {
        this.wire = wire;
        this.host = host;
        codec = new OpenApiBodySchema(wire, host);
    }

    internal static string? Shape(ITypeSymbol body, OpenApiWireSettings wire, IAssemblySymbol host)
    {
        var walk = new RequiredMembers(wire, host);
        walk.Node(body, 0);
        return walk.asks ? "[" + string.Join(",", walk.nodes) + "]" : null;
    }

    private static ITypeSymbol Bare(ITypeSymbol type) =>
        type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } wrapped
            ? wrapped.TypeArguments[0]
            : type;

    private static bool AllowsNull(ITypeSymbol type) =>
        type.IsValueType
            ? type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T
            : type.NullableAnnotation != NullableAnnotation.NotAnnotated;

    private static string? Wrapper(ITypeSymbol type) =>
        type.OriginalDefinition.ToDisplayString() is var name
        && name.StartsWith("Neemle.ApiLite.", System.StringComparison.Ordinal)
        && type is INamedTypeSymbol { TypeArguments.Length: 1 }
            ? name
            : null;

    private static int NullRule(ITypeSymbol type)
    {
        var wrapper = Wrapper(Bare(type));
        if (wrapper == "Neemle.ApiLite.Optional<T>")
        {
            var held = ((INamedTypeSymbol)Bare(type)).TypeArguments[0];
            return held.IsValueType && !AllowsNull(held) ? NotNull : 0;
        }

        return wrapper is null && !OpenApiBodySchema.IsAnyJson(Bare(type)) && !AllowsNull(type) ? NotNull : 0;
    }

    private bool OwnForm(ITypeSymbol type) => wire.SystemTextJson
        && (OpenApiBodySchema.Converted(type.GetAttributes())
            || wire.Shape.Listed.Any(listed => listed.Type == OpenApiBodySchema.Identity(type)));

    private int Node(ITypeSymbol declared, int depth)
    {
        var type = Bare(declared);
        if (Wrapper(type) is { } wrapper)
            return wrapper == "Neemle.ApiLite.Optional<T>"
                ? Node(((INamedTypeSymbol)type).TypeArguments[0], depth)
                : -1;
        if (OpenApiBodySchema.IsAnyJson(type) || OpenApiBodySchema.IsFieldObject(type)
            || OpenApiBodySchema.Scalar(type) is not null || OwnForm(type))
            return -1;
        var id = type.WithNullableAnnotation(NullableAnnotation.NotAnnotated).ToDisplayString(Annotated);
        if (known.TryGetValue(id, out var index)) return index;
        var element = OpenApiBodySchema.DictionaryValue(type) ?? OpenApiBodySchema.Item(type);
        var named = element is null ? OpenApiBodySchema.Referable(type) : null;
        if ((element is null && named is null) || depth >= MaxDepth) return -1;
        index = nodes.Count;
        known.Add(id, index);
        nodes.Add("");
        nodes[index] = element is null ? Object(named!, depth + 1) : Element(element, depth + 1);
        return index;
    }

    private string Element(ITypeSymbol element, int depth) =>
        "[" + Ask(NullRule(element)) + "," + Node(element, depth) + "]";

    private int Ask(int flags)
    {
        asks |= flags != 0;
        return flags;
    }

    private string Object(INamedTypeSymbol type, int depth)
    {
        var members = new List<string>();
        foreach (var member in codec.Members(type))
            if (codec.Name(member) is { } name)
                members.Add("\"" + JsonEncodedText.Encode(name) + "\":" + Entry(type, member, depth));
        return "{" + string.Join(",", members) + "}";
    }

    // Whether a request must carry the member at all: the one predicate the check of REST bodies and the OpenAPI
    // document share.
    internal static bool Demands(
        OpenApiWireSettings wire, IAssemblySymbol host, INamedTypeSymbol owner, ISymbol member) =>
        (new RequiredMembers(wire, host).Flags(owner, member) & Present) != 0;

    private string Entry(INamedTypeSymbol owner, ISymbol member, int depth)
    {
        var flags = Ask(Flags(owner, member));
        var unread = OpenApiBodySchema.Converted(member.GetAttributes())
            || (member is IPropertySymbol property && ConfiguredMapContainer.Marks(property) is not null);
        return "[" + flags + "," + (unread ? -1 : Node(OpenApiBodySchema.TypeOf(member), depth)) + "]";
    }

    private int Flags(INamedTypeSymbol owner, ISymbol member)
    {
        var type = OpenApiBodySchema.TypeOf(member);
        var attributes = member.GetAttributes();
        var flags = IsMarked(member, attributes) ? Present : 0;
        if (OpenApiBodySchema.Converted(attributes)) return flags;

        var nullRule = NullRule(type);
        flags |= nullRule;
        if (nullRule != 0 && Wrapper(Bare(type)) is null && !HasDefault(owner, member)) flags |= Present;

        return flags;
    }

    private bool IsMarked(ISymbol member, IEnumerable<AttributeData> attributes) =>
        member is IPropertySymbol { IsRequired: true } or IFieldSymbol { IsRequired: true }
        || attributes.Any(a => System.Array.IndexOf(Marks, a.ClassName()) is var at
            && (at == 0 || (at == 1 && !wire.SystemTextJson)));

    // A member left out keeps a value the application chose: the default of the constructor parameter that binds it, its
    // initializer, or what the constructor assigns to it; null and default! are no value. The codec of the default JSON
    // path sets every init-only member, so an initializer of one is lost there, and what a constructor assigns to one
    // does not survive both paths. A member of a referenced assembly cannot be read, so none is assumed lost.
    private bool HasDefault(INamedTypeSymbol owner, ISymbol member)
    {
        var type = OpenApiBodySchema.TypeOf(member);
        if (member is IPropertySymbol property
            && WireMembers.Parameter(property, owner, host, wire.SystemTextJson) is { } bound)
            return bound.HasExplicitDefaultValue && (type.IsValueType || bound.ExplicitDefaultValue is not null);
        if (member.DeclaringSyntaxReferences.IsEmpty) return true;
        var initOnly = member is IPropertySymbol { SetMethod.IsInitOnly: true };
        if (initOnly && !wire.SystemTextJson) return false;
        return member.DeclaringSyntaxReferences.Select(r => r.GetSyntax()).Any(syntax => syntax switch
        {
            PropertyDeclarationSyntax { Initializer: { } set } => Holds(set.Value, type),
            VariableDeclaratorSyntax { Initializer: { } set } => Holds(set.Value, type),
            _ => false,
        }) || (!initOnly && Assigned(owner, member, type));
    }

    private bool Assigned(INamedTypeSymbol owner, ISymbol member, ITypeSymbol type)
    {
        var declaring = member.ContainingType;
        var runs = SymbolEqualityComparer.Default.Equals(declaring, owner)
            ? WireMembers.Constructor(owner, host, wire.SystemTextJson)
            : declaring.InstanceConstructors.Where(c => !c.IsImplicitlyDeclared).ToArray() is [var only] ? only : null;
        return runs is not null && runs.DeclaringSyntaxReferences
            .Select(r => r.GetSyntax()).OfType<ConstructorDeclarationSyntax>()
            .SelectMany(Statements)
            .OfType<AssignmentExpressionSyntax>()
            .Any(set => set.IsKind(SyntaxKind.SimpleAssignmentExpression) && Target(set.Left) == member.Name
                && Holds(set.Right, type));
    }

    private static IEnumerable<ExpressionSyntax> Statements(ConstructorDeclarationSyntax constructor) =>
        constructor.ExpressionBody is { } arrow
            ? [arrow.Expression]
            : constructor.Body?.Statements.OfType<ExpressionStatementSyntax>().Select(s => s.Expression) ?? [];

    private static string? Target(ExpressionSyntax left) => left switch
    {
        IdentifierNameSyntax name => name.Identifier.ValueText,
        MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax } own => own.Name.Identifier.ValueText,
        _ => null,
    };

    private static bool Holds(ExpressionSyntax value, ITypeSymbol type)
    {
        var suppressed = false;
        while (true)
        {
            switch (value)
            {
                case PostfixUnaryExpressionSyntax forced
                    when forced.IsKind(SyntaxKind.SuppressNullableWarningExpression):
                    suppressed = true;
                    value = forced.Operand;
                    break;
                case ParenthesizedExpressionSyntax grouped:
                    value = grouped.Expression;
                    break;
                case CastExpressionSyntax cast:
                    value = cast.Expression;
                    break;
                default:
                    var empty = value.IsKind(SyntaxKind.NullLiteralExpression)
                        || value.IsKind(SyntaxKind.DefaultLiteralExpression)
                        || value.IsKind(SyntaxKind.DefaultExpression);
                    return !empty || (type.IsValueType && !suppressed);
            }
        }
    }
}
