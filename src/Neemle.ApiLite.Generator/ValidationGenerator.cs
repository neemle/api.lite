using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Neemle.ApiLite.Generator;

[Generator]
public sealed class ValidationGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var types = context.SyntaxProvider.CreateSyntaxProvider(
                static (n, _) => n is TypeDeclarationSyntax,
                static (ctx, _) => ctx.SemanticModel.GetDeclaredSymbol(ctx.Node) as INamedTypeSymbol)
            .ReadUnlessStoodDown(context.Flag(), static (t, _) => Read(t))
            .Where(static x => x is not null)
            .Collect();

        context.RegisterApiLiteOutput(types, static (spc, models) => Emit(spc, models));
    }

    private static ValidatedType? Read(INamedTypeSymbol? t)
    {
        if (t is null || !Emittable(t)) return null;
        var rules = RuleSet(t);
        return rules.Count == 0 ? null : new ValidatedType(t.ToDisplayString(), rules.ToImmutableArray());
    }

    // An overload is written only for a type declared in this compilation's source (GeneratedValidation is internal, so
    // a referenced assembly's overloads are not visible here) and only for a type that is not generic and that no
    // generic type encloses (Roslyn's IsGenericType is true for both): a closed Payload<Guid> still names the open
    // Payload<T> declaration, and a non-generic Validate parameter cannot name an open type parameter.
    private static bool Emittable(INamedTypeSymbol t) => InSource(t) && !t.IsGenericType;

    private static bool InSource(INamedTypeSymbol t) => t.Locations.Any(l => l.IsInSource);

    // A validator overload is written for the type exactly when Read returns a model, and the REST endpoint calls it
    // exactly when this says so: one predicate, so a body's call and its overload cannot disagree.
    internal static bool HasValidator(INamedTypeSymbol type) => Read(type) is not null;

    // The type has at least one effective rule, whether or not an overload can be written for it: the question
    // "is the type's validation attribute doing anything" that Read cannot answer for a type it refuses.
    internal static bool HasRules(INamedTypeSymbol type) => RuleSet(type).Count > 0;

    // Why no validator overload is written for the type: null exactly when Emittable, else the first of these that
    // holds. The type's own arity is tested before its containers, because a generic type nested in a generic type
    // is generic itself and its own parameters are the nearer cause.
    internal static string? NoValidatorReason(INamedTypeSymbol type)
    {
        if (Emittable(type)) return null;
        if (!InSource(type)) return "it is declared in a referenced assembly";
        return type.Arity > 0 ? "it is generic" : "it is nested in a generic type";
    }

    // The one rule loop: every effective rule of the type, with no question of whether an overload can be written for
    // it. The rules are those of the type's own properties, then those of each base type's properties the validator can
    // read as d.Name (not hidden by a member of a more derived type, an instance property with a public getter, or an
    // internal one of the same assembly). A property's rules include those of the properties it overrides: the
    // attributes are inherited, so [Required] on a virtual property still applies to its override, when the override is
    // itself one the validator can read (an inherited rule never makes d.Name name a member the validator cannot
    // reach).
    private static List<Rule> RuleSet(INamedTypeSymbol t)
    {
        var rules = new List<Rule>();
        var hidden = new HashSet<string>(System.StringComparer.Ordinal);
        for (var x = t; x is not null; x = x.BaseType)
        {
            var own = SymbolEqualityComparer.Default.Equals(x, t);
            foreach (var p in x.GetMembers().OfType<IPropertySymbol>())
                if (own || (!hidden.Contains(p.Name) && Readable(p, t)))
                    AddRules(rules, p, Readable(p, t));
            // GetMembers, not MemberNames: the names of nested types hide a base property too, and MemberNames
            // leaves them out.
            hidden.UnionWith(x.GetMembers().Select(m => m.Name));
        }
        return rules.Distinct().ToList();
    }

    private static bool Readable(IPropertySymbol p, INamedTypeSymbol t)
    {
        if (p.IsStatic || p.IsIndexer || p.GetMethod is not { } get) return false;
        return get.DeclaredAccessibility == Accessibility.Public
            || (get.DeclaredAccessibility is Accessibility.Internal or Accessibility.ProtectedOrInternal
                && SymbolEqualityComparer.Default.Equals(p.ContainingAssembly, t.ContainingAssembly));
    }

    private static void AddRules(List<Rule> rules, IPropertySymbol p, bool inherits)
    {
        var isString = p.Type.SpecialType == SpecialType.System_String;
        var inner = p.Type is INamedTypeSymbol { IsGenericType: true } n
            && n.ConstructedFrom.SpecialType == SpecialType.System_Nullable_T ? n.TypeArguments[0] : null;
        var isNullableValue = inner is not null && DefaultIsAbsent(inner);
        var isValue = inner is null && DefaultIsAbsent(p.Type);

        var attributes = p.GetAttributes().AsEnumerable();
        for (var o = inherits ? p.OverriddenProperty : null; o is not null; o = o.OverriddenProperty)
            attributes = attributes.Concat(o.GetAttributes());
        foreach (var a in attributes)
        {
            // Value of an array-kind constant throws, and a body type from a referenced assembly carries such attributes
            // (MemberNotNull and the like), so only a primitive first argument is read.
            var num = a.ConstructorArguments.Length > 0 && a.ConstructorArguments[0] is { Kind: TypedConstantKind.Primitive, Value: int v } ? v : 0;
            switch (a.AttributeClass?.ToDisplayString())
            {
                case "Neemle.ApiLite.Validation.RequiredAttribute":
                    if (isString) rules.Add(new Rule(p.Name, "required", 0));
                    else if (isNullableValue) rules.Add(new Rule(p.Name, "required-nullable", 0));
                    else if (isValue) rules.Add(new Rule(p.Name, "required-value", 0));
                    break;
                case "Neemle.ApiLite.Validation.EmailAttribute": if (isString) rules.Add(new Rule(p.Name, "email", 0)); break;
                case "Neemle.ApiLite.Validation.MinLengthAttribute": if (isString) rules.Add(new Rule(p.Name, "min", num)); break;
                case "Neemle.ApiLite.Validation.MaxLengthAttribute": if (isString) rules.Add(new Rule(p.Name, "max", num)); break;
            }
        }
    }

    private static bool DefaultIsAbsent(ITypeSymbol t)
    {
        if (t.TypeKind == TypeKind.Enum) return false;
        if (t.ToDisplayString() is "System.Guid" or "System.DateTime" or "System.DateTimeOffset") return true;
        return t.SpecialType is SpecialType.System_Int16 or SpecialType.System_Int32 or SpecialType.System_Int64
            or SpecialType.System_UInt16 or SpecialType.System_UInt32 or SpecialType.System_UInt64
            or SpecialType.System_Byte or SpecialType.System_SByte
            or SpecialType.System_Single or SpecialType.System_Double or SpecialType.System_Decimal;
    }

    private static void Emit(SourceProductionContext spc, ImmutableArray<ValidatedType?> models)
    {
        var distinct = models.Where(m => m is not null).Select(m => m!)
            .GroupBy(m => m.TypeFull).Select(g => g.First()).ToArray();
        if (distinct.Length == 0) return;

        var code = ValidationEmit.Render(
            distinct.Select(m => (m.TypeFull, m.Rules.Select(r => (r.Prop, r.Kind, r.N)).ToArray())).ToArray());
        spc.AddSource("ApiLite.Validators.g.cs", code);
    }

    private sealed record ValidatedType(string TypeFull, ImmutableArray<Rule> Rules);
    private sealed record Rule(string Prop, string Kind, int N);
}
