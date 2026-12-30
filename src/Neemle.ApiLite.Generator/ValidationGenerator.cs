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

    // The attributes this generator reads: the registry, and in a test the registry with a kind added.
    private readonly IReadOnlyList<ValidationKind> kinds;

    public ValidationGenerator() : this(ValidationKinds.All)
    {
    }

    internal ValidationGenerator(IReadOnlyList<ValidationKind> kinds)
    {
        this.kinds = kinds;
    }

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var registry = kinds;
        var codec = context.AnalyzerConfigOptionsProvider.Select(static (o, _) =>
            (Wire: OpenApiWireSettings.From(o.GlobalOptions),
                List: ValidationOptions.From(ApiLiteBindings.From(o.GlobalOptions)).ListErrors));
        var types = context.SyntaxProvider.CreateSyntaxProvider(
                static (n, _) => n is TypeDeclarationSyntax t && MayHaveRules(t),
                static (ctx, _) => (TypeDeclarationSyntax)ctx.Node)
            .Combine(codec)
            // A symbol this stage reads is declared in the compilation being generated, so its containing assembly is
            // that compilation's assembly: the assembly is worked out here, inside the gated read, and no pipeline
            // value carries an IAssemblySymbol.
            .ReadNodesUnlessStoodDown(context.Flag(), context.CompilationProvider, (c, pair, cancellation) =>
                c.ReadDeclared<INamedTypeSymbol, ValidatedType?>(
                    pair.Left, cancellation,
                    t => ReadDeclaration(c, t, registry, (pair.Right.Wire.In(c), pair.Right.List))))
            .WithTrackingName(ReadStep)
            .Where(static x => x is not null)
            .Collect();

        context.RegisterApiLiteOutput(
            types.Combine(ValidationOptions.Provider(context)),
            static (spc, pair) => Emit(spc, pair.Left, pair.Right.ListErrors));
        context.RegisterApiLiteOutput(ValidationOptions.Provider(context), static (spc, options) =>
        {
            foreach (var refused in options.Refused)
                spc.ReportDiagnostic(Diagnostic.Create(
                    PropertyValueRefused, null, refused.Property, refused.Value, refused.Accepted, refused.Used));
        });
    }

    private static bool MayHaveRules(TypeDeclarationSyntax t) =>
        t.BaseList is not null
        || HasAttributedParameter(t.ParameterList)
        || t.Members.OfType<ConstructorDeclarationSyntax>().Any(c => HasAttributedParameter(c.ParameterList))
        || t.Members.OfType<PropertyDeclarationSyntax>().Any(p => p.AttributeLists.Count > 0)
        || t.Members.OfType<IndexerDeclarationSyntax>().Any(p => p.AttributeLists.Count > 0);

    private static bool HasAttributedParameter(ParameterListSyntax? list) =>
        list?.Parameters.Any(p => p.AttributeLists.Count > 0) == true;

    private static ValidatedType? ReadDeclaration(
        Compilation compilation, INamedTypeSymbol t, IReadOnlyList<ValidationKind> kinds,
        (OpenApiWireSettings Wire, bool List) naming)
    {
        var read = Read(t, t.ContainingAssembly!, kinds, naming.Wire.Ignore, naming);
        var parameters = ConstructorParameterRules.Read(compilation, t, kinds).ToImmutableArray();
        var conflicts = Conflicts(t, kinds).ToImmutableArray();
        if (read is null && parameters.Length == 0 && conflicts.Length == 0) return null;
        read ??= new ValidatedType(
            t.ToDisplayString(), ImmutableArray<ValidationRule>.Empty, ImmutableArray<SkippedRule>.Empty,
            ImmutableArray<BadTemplate>.Empty, ImmutableArray<RefusedRule>.Empty);
        return read with
        {
            Parameters = parameters, Scope = ValidatorAccess.FileScope(t), Valids = [.. Valids(t, read.Rules)],
            Conflicts = conflicts,
        };
    }

    // The keywords a property of the type states both by a validation attribute and by its [ApiParam], at the property.
    private static IEnumerable<ApiParamConflict> Conflicts(INamedTypeSymbol t, IReadOnlyList<ValidationKind> kinds)
    {
        foreach (var property in t.GetMembers().OfType<IPropertySymbol>())
        {
            if (ApiParams.Read(property) is not { } doc) continue;
            var at = Place.Of(property.Locations.FirstOrDefault());
            if (doc.Unread is { } unread)
                yield return new ApiParamConflict(t.ToDisplayString(), property.Name, unread, null, at);
            foreach (var (keyword, equal) in ValidationApiParamConflicts.Compare(property, doc, kinds).Twins)
                yield return new ApiParamConflict(t.ToDisplayString(), property.Name, keyword, equal, at);
        }
    }

    private static IEnumerable<(string Member, Place At)> Valids(
        INamedTypeSymbol t, IReadOnlyList<ValidationRule> rules)
    {
        var members = new HashSet<string>(
            rules.Where(rule => rule.Kind == ValidationKinds.ValidKind).Select(rule => rule.Member),
            System.StringComparer.Ordinal);
        return RuleProperties(t).Where(property => members.Contains(property.Name))
            .Select(property => (property.Name, ValidPlace(t, property)));
    }

    private static Place ValidPlace(INamedTypeSymbol t, IPropertySymbol property)
    {
        var written = ValidationRules.Applied(property, true, [ValidationKinds.Valid])
            .Where(applied => SymbolEqualityComparer.Default.Equals(
                applied.Declared.ContainingAssembly, t.ContainingAssembly))
            .Select(applied => applied.Attribute.ApplicationSyntaxReference)
            .FirstOrDefault(reference => reference is not null);
        return written is null
            ? Place.OfType(t)
            : Place.Of(written);
    }

    // The rules the server checks on a body of the type: those of the validator written for it, and none where no
    // validator is written. The OpenAPI document publishes from these.
    internal static IReadOnlyList<ValidationRule> Enforced(INamedTypeSymbol type, IAssemblySymbol assembly) =>
        Read(type, assembly, ValidationKinds.All, WireIgnore.Default) is { } model ? model.Rules : [];

    private static ValidatedType? Read(
        INamedTypeSymbol t, IAssemblySymbol assembly, IReadOnlyList<ValidationKind> kinds, WireIgnore codec,
        (OpenApiWireSettings Wire, bool List)? naming = null)
    {
        if (!InSource(t, assembly)) return null;
        // A type no overload is written for (generic, or nested in a generic type) has no rules in its model, but its
        // skipped rules are still reported, where they are declared.
        var rules = Emittable(t, assembly) ? RestNamed(t, RuleSet(t, kinds), naming) : [];
        var skipped = SkippedRules(t, assembly, kinds, codec);
        var bad = ValidationFindings.BadTemplates(t, assembly, kinds);
        var refused = ValidationFindings.Refusals(t, assembly, kinds);
        return rules.Count == 0 && skipped.Count == 0 && bad.Count == 0 && refused.Count == 0
            ? null
            : new ValidatedType(
                t.ToDisplayString(), rules.ToImmutableArray(), skipped.ToImmutableArray(), bad.ToImmutableArray(),
                refused.ToImmutableArray());
    }

    // An overload is written only for a type declared in this compilation's source (GeneratedValidation is internal, so
    // a referenced assembly's overloads are not visible here) and only for a type no generic type encloses: a closed
    // Payload<Guid> still names the open Payload<T> declaration, and a non-generic Validate parameter cannot name an
    // open type parameter. A type from a project reference has source locations too, so the containing assembly is
    // what says the type is this compilation's own.
    private static bool Emittable(INamedTypeSymbol t, IAssemblySymbol assembly) =>
        NoValidatorReason(t, assembly) is null;

    // Declared in this compilation: the containing assembly is its own and the declaration is in source.
    internal static bool InSource(INamedTypeSymbol t, IAssemblySymbol assembly) =>
        SymbolEqualityComparer.Default.Equals(t.ContainingAssembly, assembly) && t.Locations.Any(l => l.IsInSource);

    // A validator overload is written for the type exactly when Read returns a model, and the REST endpoint calls it
    // exactly when this says so: one predicate, so a body's call and its overload cannot disagree.
    internal static bool HasValidator(INamedTypeSymbol type, IAssemblySymbol assembly) =>
        HasValidator(type, assembly, ValidationKinds.All);

    // The same for a registry other than the shipped one: the registry a generator was given reads the type, so a kind
    // it holds counts here as it does there (a test injects one).
    internal static bool HasValidator(
        INamedTypeSymbol type, IAssemblySymbol assembly, IReadOnlyList<ValidationKind> kinds) =>
        Read(type, assembly, kinds, WireIgnore.Default) is { Rules.Count: > 0 };

    internal static bool HasRestValidator(INamedTypeSymbol type, OpenApiWireSettings wire, bool list = false) =>
        ValidEmit.RestTypes(ValidEmit.Acyclic([.. ValidTargets.Walk(type, type.ContainingAssembly)
            .Select(reached => (ValidTargets.Shown(reached),
                RestNamed(reached, RuleSet(reached, ValidationKinds.All), (wire, list)).ToArray()))]), list)
            .Contains(ValidTargets.Shown(type));

    private static bool NamesRest(ValidationRule rule) =>
        rule.Template.Contains("{Field}") || rule.Kind == ValidationKinds.ValidKind;

    private static List<ValidationRule> RestNamed(
        INamedTypeSymbol t, List<ValidationRule> rules, (OpenApiWireSettings Wire, bool List)? naming)
    {
        if (naming is not { } named || !(named.List || rules.Any(NamesRest))) return rules;
        var codec = new OpenApiBodySchema(named.Wire, t.ContainingAssembly);
        var properties = RuleProperties(t).GroupBy(p => p.Name).ToDictionary(g => g.Key, g => g.First());
        return [.. rules.Select(rule => rule with { Rest = codec.Name(properties[rule.Member]) ?? rule.Wire })];
    }

    // The same for a symbol known to be declared in the compilation being generated (its containing assembly is that
    // compilation's): the form the unit tests of this predicate use. Generator code passes the compilation's assembly.
    internal static bool HasValidator(INamedTypeSymbol type) => HasValidator(type, type.ContainingAssembly);

    // The type declares at least one rule, whether or not an overload can be written for it: the question
    // "is the type's validation attribute doing anything" that Read cannot answer for a type it refuses.
    // A rule on a property the validator cannot read counts: it is a rule that is not checked.
    internal static bool HasRules(INamedTypeSymbol type) => HasRules(type, ValidationKinds.All);

    internal static bool HasRules(INamedTypeSymbol type, IReadOnlyList<ValidationKind> kinds) =>
        HasRules(type, kinds, WireIgnore.Default);

    internal static bool HasRules(INamedTypeSymbol type, WireIgnore codec) =>
        HasRules(type, ValidationKinds.All, codec);

    private static bool HasRules(INamedTypeSymbol type, IReadOnlyList<ValidationKind> kinds, WireIgnore codec) =>
        RuleProperties(type)
            .Concat(Unreadable(type))
            .Concat(Displaced(type, codec))
            .Any(property => ValidationRules.Declares(property, true, kinds))
        || InterfaceRules.Unread(type, type.ContainingAssembly, kinds, false).Any();

    private static IEnumerable<IPropertySymbol> Unreadable(INamedTypeSymbol type)
    {
        for (var x = type; x is not null; x = x.BaseType)
            foreach (var property in x.GetMembers().OfType<IPropertySymbol>())
                if (!Readable(property, type))
                    yield return property;
    }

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
        if (!InSource(type, assembly)) return "it is declared in a referenced assembly";
        if (type.Arity > 0) return "it is generic";
        return type.IsGenericType ? "it is nested in a generic type" : ValidatorAccess.Unnameable(type);
    }

    private static List<ValidationRule> RuleSet(INamedTypeSymbol t, IReadOnlyList<ValidationKind> kinds) =>
        RuleProperties(t).SelectMany(p => ValidationRules.Read(p, true, kinds, t.ContainingAssembly))
            .Distinct().ToList();

    internal static IEnumerable<IPropertySymbol> RuleProperties(INamedTypeSymbol t) =>
        EffectiveProperties(t).Where(p => Readable(p, t));

    private static IEnumerable<IPropertySymbol> EffectiveProperties(INamedTypeSymbol t)
    {
        var hidden = new HashSet<string>(System.StringComparer.Ordinal);
        for (var x = t; x is not null; x = x.BaseType)
        {
            var own = SymbolEqualityComparer.Default.Equals(x, t);
            foreach (var p in x.GetMembers().OfType<IPropertySymbol>())
                if (own || p.IsIndexer || !hidden.Contains(p.Name))
                    yield return p;
            hidden.UnionWith(x.GetMembers()
                .Where(m => Visible(m, t) && m is not INamedTypeSymbol { Arity: > 0 })
                .Select(m => m.Name));
        }
    }

    // A member the generated validator, which stands outside the type, finds when it looks up d.Name: public, or
    // internal in the assembly of the type (the validator is written into that assembly) or in one that grants it
    // InternalsVisibleTo.
    private static bool Visible(ISymbol m, INamedTypeSymbol t) =>
        m.DeclaredAccessibility == Accessibility.Public
        || (m.DeclaredAccessibility is Accessibility.Internal or Accessibility.ProtectedOrInternal
            && (SymbolEqualityComparer.Default.Equals(m.ContainingAssembly, t.ContainingAssembly)
                || m.ContainingAssembly.GivesAccessTo(t.ContainingAssembly)));

    private static bool Readable(IPropertySymbol p, INamedTypeSymbol t)
    {
        if (p.IsStatic || p.IsIndexer || ValidatorAccess.ObsoleteProperty(p) || Getter(p) is not { } get) return false;
        return get.DeclaredAccessibility == Accessibility.Public
            || (get.DeclaredAccessibility is Accessibility.Internal or Accessibility.ProtectedOrInternal
                && SymbolEqualityComparer.Default.Equals(get.ContainingAssembly, t.ContainingAssembly));
    }

    private static IMethodSymbol? Getter(IPropertySymbol p) =>
        Chain(p).Select(declared => declared.GetMethod).FirstOrDefault(get => get is not null);

    internal static IEnumerable<IPropertySymbol> Chain(IPropertySymbol p)
    {
        for (var x = p; x is not null; x = x.OverriddenProperty) yield return x;
    }

    private static void Emit(SourceProductionContext spc, ImmutableArray<ValidatedType?> models, bool list)
    {
        var distinct = models.Where(m => m is not null).Select(m => m!)
            .GroupBy(m => (m.TypeFull, m.Scope)).Select(g => g.First()).ToArray();
        ReportSkipped(spc, distinct.SelectMany(m => m.Skipped).Distinct());
        ReportBadTemplates(spc, distinct.SelectMany(m => m.Bad).Distinct());
        ReportRefusals(spc, distinct.SelectMany(m => m.Refused).Distinct());
        ConstructorParameterRules.Report(
            spc, models.Where(m => m is not null).SelectMany(m => m!.Parameters).Distinct());
        foreach (var conflict in models.Where(m => m is not null).SelectMany(m => m!.Conflicts).Distinct())
            spc.ReportDiagnostic(Diagnostic.Create(
                Described(conflict.Equal), conflict.At.Where(), conflict.Type, conflict.Member, conflict.Keyword));
        distinct = [.. distinct.Where(m => m.Rules.Count > 0)];
        if (distinct.Length == 0) return;

        var types = distinct.Select(m => (m.TypeFull, m.Rules.ToArray())).ToArray();
        ReportCycles(spc, distinct, types);
        spc.AddSource("ApiLite.Validators.g.cs", ValidationEmit.Render(types, list));
    }

    private sealed record ValidatedType(
        string TypeFull, EquatableArray<ValidationRule> Rules, EquatableArray<SkippedRule> Skipped,
        EquatableArray<BadTemplate> Bad, EquatableArray<RefusedRule> Refused)
    {
        internal EquatableArray<ParameterRule> Parameters { get; init; }

        internal EquatableArray<(string Member, Place At)> Valids { get; init; }

        internal EquatableArray<ApiParamConflict> Conflicts { get; init; }

        internal string Scope { get; init; } = "";
    }
}
