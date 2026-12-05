using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Neemle.ApiLite.Generator;

[Generator]
public sealed partial class ValidationGenerator : IIncrementalGenerator
{
    // The name of the one pipeline step that reads a declared type into a validation model: tracked so a test can see
    // that the stage does not run while the generators stand down.
    internal const string ReadStep = "ApiLiteValidationRead";

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        // A rule needs a validation attribute on a property or on a primary-constructor parameter of the type, or one
        // inherited from a base type (which needs a base list: an override of a base member needs one too). A type with
        // none of the three has no rule, so the syntactic test only narrows the nodes the read stage visits.
        var types = context.SyntaxProvider.CreateSyntaxProvider(
                static (n, _) => n is TypeDeclarationSyntax t && MayHaveRules(t),
                static (ctx, _) => (TypeDeclarationSyntax)ctx.Node)
            // A symbol this stage reads is declared in the compilation being generated, so its containing assembly is
            // that compilation's assembly: the assembly is worked out here, inside the gated read, and no pipeline
            // value carries an IAssemblySymbol.
            .ReadNodesUnlessStoodDown(context.Flag(), context.CompilationProvider, static (c, node, cancellation) =>
                c.DeclaredSymbol<INamedTypeSymbol>(node, cancellation) is { } t
                    ? Read(t, t.ContainingAssembly)
                    : null)
            .WithTrackingName(ReadStep)
            .Where(static x => x is not null)
            .Collect();

        context.RegisterApiLiteOutput(types, static (spc, models) => Emit(spc, models));
    }

    private static bool MayHaveRules(TypeDeclarationSyntax t) =>
        t.BaseList is not null
        || t.ParameterList?.Parameters.Any(p => p.AttributeLists.Count > 0) == true
        || t.Members.OfType<PropertyDeclarationSyntax>().Any(p => p.AttributeLists.Count > 0)
        || t.Members.OfType<IndexerDeclarationSyntax>().Any(p => p.AttributeLists.Count > 0);

    private static ValidatedType? Read(INamedTypeSymbol? t, IAssemblySymbol? assembly)
    {
        if (t is null || assembly is null || !InSource(t, assembly)) return null;
        // A type no overload is written for (generic, or nested in a generic type) has no rules in its model, but its
        // skipped rules are still reported, where they are declared.
        var rules = Emittable(t, assembly) ? RuleSet(t) : [];
        var skipped = SkippedRules(t);
        return rules.Count == 0 && skipped.Count == 0
            ? null
            : new ValidatedType(t.ToDisplayString(), rules.ToImmutableArray(), skipped.ToImmutableArray());
    }

    // An overload is written only for a type declared in this compilation's source (GeneratedValidation is internal, so
    // a referenced assembly's overloads are not visible here) and only for a type no generic type encloses: a closed
    // Payload<Guid> still names the open Payload<T> declaration, and a non-generic Validate parameter cannot name an
    // open type parameter. A type from a project reference has source locations too, so the containing assembly is
    // what says the type is this compilation's own.
    private static bool Emittable(INamedTypeSymbol t, IAssemblySymbol assembly)
    {
        if (!InSource(t, assembly)) return false;
        for (var x = t; x is not null; x = x.ContainingType)
            if (x.IsGenericType) return false;
        return true;
    }

    // Declared in this compilation: the containing assembly is its own and the declaration is in source.
    private static bool InSource(INamedTypeSymbol t, IAssemblySymbol assembly) =>
        SymbolEqualityComparer.Default.Equals(t.ContainingAssembly, assembly) && t.Locations.Any(l => l.IsInSource);

    // A validator overload is written for the type exactly when Read returns a model, and the REST endpoint calls it
    // exactly when this says so: one predicate, so a body's call and its overload cannot disagree.
    internal static bool HasValidator(INamedTypeSymbol type, IAssemblySymbol assembly) =>
        Read(type, assembly) is { Rules.Count: > 0 };

    // The same for a symbol known to be declared in the compilation being generated (its containing assembly is that
    // compilation's): the form the unit tests of this predicate use. Generator code passes the compilation's assembly.
    internal static bool HasValidator(INamedTypeSymbol type) => HasValidator(type, type.ContainingAssembly);

    // The type has at least one effective rule, whether or not an overload can be written for it: the question
    // "is the type's validation attribute doing anything" that Read cannot answer for a type it refuses.
    // A rule on a property the validator cannot read counts: it is a rule that is not checked.
    internal static bool HasRules(INamedTypeSymbol type) => RuleSet(type).Count > 0 || SkippedRules(type).Count > 0;

    // The same for a symbol known to be declared in the compilation being generated; generator code passes the
    // compilation's assembly.
    internal static string? NoValidatorReason(INamedTypeSymbol type) =>
        NoValidatorReason(type, type.ContainingAssembly);

    // Why no validator overload is written for the type: null exactly when Emittable, else the first of these that
    // holds. The type's own arity is tested before its containers, because a generic type nested in a generic type
    // is generic itself and its own parameters are the nearer cause. A type of a project reference has source
    // locations but another assembly, so it is a referenced type.
    internal static string? NoValidatorReason(INamedTypeSymbol type, IAssemblySymbol assembly)
    {
        if (Emittable(type, assembly)) return null;
        if (!InSource(type, assembly)) return "it is declared in a referenced assembly";
        return type.Arity > 0 ? "it is generic" : "it is nested in a generic type";
    }

    // The one rule loop: every effective rule of the type, with no question of whether an overload can be written for
    // it. The rules are those of the type's own properties, then those of each base type's properties the validator can
    // read as d.Name (not hidden by a member of a more derived type the validator can name, an instance property with a
    // public getter, or an internal one of the same assembly). A property's rules include those of the properties it
    // overrides: the attributes are inherited, so [Required] on a virtual property still applies to its override, when
    // the override is itself one the validator can read (an inherited rule never makes d.Name name a member the
    // validator cannot reach).
    private static List<Rule> RuleSet(INamedTypeSymbol t)
    {
        var rules = new List<Rule>();
        var hidden = new HashSet<string>(System.StringComparer.Ordinal);
        for (var x = t; x is not null; x = x.BaseType)
        {
            var own = SymbolEqualityComparer.Default.Equals(x, t);
            foreach (var p in x.GetMembers().OfType<IPropertySymbol>())
                if (Readable(p, t) && (own || !hidden.Contains(p.Name)))
                    AddRules(rules, p, true);
            // GetMembers, not MemberNames: the names of nested types hide a base property too, and MemberNames
            // leaves them out. Only a member the validator can name hides: a private or protected one is no
            // candidate for d.Name, which still binds to the base property.
            hidden.UnionWith(x.GetMembers().Where(m => Visible(m, t)).Select(m => m.Name));
        }
        return rules.Distinct().ToList();
    }

    // A member the generated validator, which stands outside the type, finds when it looks up d.Name: public, or
    // internal in the assembly of the type (the validator is written into that assembly).
    private static bool Visible(ISymbol m, INamedTypeSymbol t) =>
        m.DeclaredAccessibility == Accessibility.Public
        || (m.DeclaredAccessibility is Accessibility.Internal or Accessibility.ProtectedOrInternal
            && SymbolEqualityComparer.Default.Equals(m.ContainingAssembly, t.ContainingAssembly));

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
        var isNullOnly = inner is not null && DefaultIsPresent(inner);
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
                    else if (isNullOnly) rules.Add(new Rule(p.Name, "required-null", 0));
                    else if (isValue) rules.Add(new Rule(p.Name, "required-value", 0));
                    break;
                case "Neemle.ApiLite.Validation.EmailAttribute": if (isString) rules.Add(new Rule(p.Name, "email", 0)); break;
                case "Neemle.ApiLite.Validation.MinLengthAttribute": if (isString) rules.Add(new Rule(p.Name, "min", num)); break;
                case "Neemle.ApiLite.Validation.MaxLengthAttribute": if (isString) rules.Add(new Rule(p.Name, "max", num)); break;
            }
        }
    }

    // A nullable value type whose default is a value a caller can mean (false, the first member of an enum, the default
    // date): under [Required] only null is absent. [Required] on an Optional<T> adds no rule at all: Optional is not a
    // Nullable<T>, and what it holds is the application's to ask for.
    private static bool DefaultIsPresent(ITypeSymbol t) =>
        t.TypeKind == TypeKind.Enum
        || t.SpecialType == SpecialType.System_Boolean
        || t.ToDisplayString() == "System.DateOnly";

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
        ReportSkipped(spc, distinct.SelectMany(m => m.Skipped));
        distinct = [.. distinct.Where(m => m.Rules.Count > 0)];
        if (distinct.Length == 0) return;

        var code = ValidationEmit.Render(
            distinct.Select(m => (m.TypeFull, m.Rules.Select(r => (r.Prop, r.Kind, r.N)).ToArray())).ToArray());
        spc.AddSource("ApiLite.Validators.g.cs", code);
    }

    private sealed record ValidatedType(
        string TypeFull, EquatableArray<Rule> Rules, EquatableArray<SkippedRule> Skipped);
    private sealed record Rule(string Prop, string Kind, int N);
}
