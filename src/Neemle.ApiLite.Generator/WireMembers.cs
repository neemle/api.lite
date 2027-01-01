using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

// The rules that say which properties of a type are on the JSON wire and which of them an ignore attribute takes off
// it, in ONE place: the manifest of seen members (SeenMembers), the reach of the body graph (BodyGraph) and the
// schema of an [McpEnvelope] (McpEnvelopeSchema) all ask here, so a member one of them counts is a member the others
// count, and the codec's own plan (json.lite's Planner) is the rule they follow.
internal static class WireMembers
{
    // The ignore attributes read when the build configures none, in the order the codec reads them: json.lite's own,
    // System.Text.Json's, then WireIgnore. The build's configured names go between the second and the third.
    internal static readonly ImmutableArray<string> DefaultIgnoreNames =
    [
        "Neemle.JsonLite.JsonLiteIgnoreAttribute",
        "System.Text.Json.Serialization.JsonIgnoreAttribute",
        "Neemle.ApiLite.WireIgnoreAttribute",
    ];

    // A property the codec can consider: an instance property with no index parameter and public. This is the widest
    // set (the body graph reads it whatever the property's accessors or attributes say: it may hold more than the
    // codec writes, never less).
    internal static bool IsCandidate(IPropertySymbol property) =>
        property is { IsStatic: false, IsIndexer: false, DeclaredAccessibility: Accessibility.Public }
        && property.Parameters.Length == 0;

    // A candidate the codec can WRITE: it has a public getter.
    internal static bool IsReadable(IPropertySymbol property) =>
        IsCandidate(property) && property.GetMethod is { DeclaredAccessibility: Accessibility.Public };

    // The members of a REST request body, as its OpenAPI schema and the value checks generated for it see them: a
    // public instance property with a getter of any accessibility and no index parameter. This is the READ side of a
    // body, a rule of its own beside the codec's write rule (IsReadable): the codec writes only a public getter.
    internal static bool IsRequestMember(IPropertySymbol property) =>
        IsCandidate(property) && property.GetMethod is not null;

    internal static bool IsAssignable(
        IPropertySymbol property, INamedTypeSymbol owner, IAssemblySymbol host, bool included, bool perDeclaration)
    {
        var declarations = perDeclaration ? [property] : Chain(property);
        var setter = declarations.Select(declared => declared.SetMethod).FirstOrDefault(set => set is not null);
        return (setter is not null && (setter.DeclaredAccessibility == Accessibility.Public || included))
            || Parameter(property, owner, host, perDeclaration) is not null;
    }

    // The parameter of the constructor the codec calls that binds the property, if one does.
    internal static IParameterSymbol? Parameter(
        IPropertySymbol property, INamedTypeSymbol owner, IAssemblySymbol host, bool perDeclaration) =>
        Constructor(owner, host, perDeclaration)?.Parameters.FirstOrDefault(parameter =>
            string.Equals(parameter.Name, property.Name, System.StringComparison.OrdinalIgnoreCase)
            && SymbolEqualityComparer.Default.Equals(parameter.Type, property.Type));

    private static IEnumerable<IPropertySymbol> Chain(IPropertySymbol property)
    {
        for (var declared = property; declared is not null; declared = declared.OverriddenProperty)
            yield return declared;
    }

    internal static IMethodSymbol? Constructor(INamedTypeSymbol owner, IAssemblySymbol host, bool systemTextJson)
    {
        var all = owner.InstanceConstructors.Where(c => !c.IsImplicitlyDeclared || c.Parameters.Length == 0).ToList();
        var marked = all.Where(c => c.GetAttributes().Any(a => Marks(a, systemTextJson))).ToList();
        if (marked.Count > 1) return null;
        var chosen = marked.Count == 1 ? marked[0] : Unmarked(owner, all);
        return chosen is not null && ConstructorReachable(chosen, host) ? chosen : null;
    }

    private static IMethodSymbol? Unmarked(INamedTypeSymbol owner, List<IMethodSymbol> all)
    {
        var visible = all.Where(c => c.DeclaredAccessibility == Accessibility.Public
            && !(owner.IsRecord && c.Parameters.Length == 1
                && SymbolEqualityComparer.Default.Equals(c.Parameters[0].Type, owner))).ToList();
        return visible.Count == 1 ? visible[0] : null;
    }

    private static bool Marks(AttributeData attribute, bool systemTextJson) =>
        attribute.AttributeClass!.ToDisplayString() switch
        {
            "System.Text.Json.Serialization.JsonConstructorAttribute" => true,
            "Neemle.JsonLite.JsonLiteConstructorAttribute" => !systemTextJson,
            _ => false,
        };

    private static bool ConstructorReachable(IMethodSymbol constructor, IAssemblySymbol host) =>
        constructor.DeclaredAccessibility == Accessibility.Public
        || (constructor.DeclaredAccessibility is Accessibility.Internal or Accessibility.ProtectedOrInternal
            && constructor.ContainingAssembly.GivesAccessTo(host));

    // A getter the code generated into this compilation can call: public, or internal in the assembly the property's
    // type is declared in (a type with no source here is of another assembly, whose internals are out of reach).
    internal static bool GetterReachable(IPropertySymbol property) =>
        property.GetMethod is { } getter
        && (getter.DeclaredAccessibility == Accessibility.Public
            || (getter.DeclaredAccessibility is Accessibility.Internal or Accessibility.ProtectedOrInternal
                && !property.ContainingType.DeclaringSyntaxReferences.IsEmpty));

    // The first attribute of the first name in list order that any attribute of the property matches, the class matched
    // by the name the codec spells it with (SeenMembersCache.NameOf), never by its display name. An attribute's name is
    // worked out the first time a name is compared with it, and not at all for one the search never reaches.
    internal static AttributeData? First(
        IPropertySymbol property, ImmutableArray<string> names, SeenMembersCache cache)
    {
        if (names.IsDefaultOrEmpty) return null;
        var attributes = property.GetAttributes();
        if (attributes.IsEmpty) return null;
        var spelt = new string?[attributes.Length];
        foreach (var name in names)
            for (var i = 0; i < attributes.Length; i++)
                if ((spelt[i] ??= cache.NameOf(attributes[i])) == name) return attributes[i];
        return null;
    }

    // What the ignore attributes of the property make of it, as json.lite 0.1.1 decides (Slots.cs): a property is ONE
    // SLOT across its override chain, and the ignore attribute of the most derived declaration that carries one
    // decides, so an Always on an override leaves the member out, a Never on an override keeps it, and a declaration
    // with none defers to the declaration it overrides. Under the System.Text.Json path (cache.PerDeclaration) only
    // the declaration itself decides: an override with no attribute is not ignored whatever it overrides.
    internal static IgnoreKind Ignore(
        IPropertySymbol property, ImmutableArray<string> names, SeenMembersCache cache)
    {
        if (cache.PerDeclaration) return Declared(property, names, cache) ?? IgnoreKind.None;
        for (var declaration = property; declaration is not null; declaration = declaration.OverriddenProperty)
            if (Declared(declaration, names, cache) is { } kind) return kind;
        return IgnoreKind.None;
    }

    // The declaration whose name attributes name the property on the wire: json.lite reads every attribute but the
    // ignore attribute from the ROOT of the slot (the declaration no other overrides), so an override that is written
    // again, or brought back with a Never, keeps the name its root gives; System.Text.Json names a property by the
    // declaration it is (SeenMembersCache.PerDeclaration).
    internal static IPropertySymbol NameSource(IPropertySymbol property, SeenMembersCache cache)
    {
        while (!cache.PerDeclaration && property.OverriddenProperty is { } overridden) property = overridden;
        return property;
    }

    // What the first matching ignore attribute of ONE declaration makes of the member, or null when the declaration
    // carries none: no matching attribute, or one whose condition cannot be read or is not one the codec knows (an
    // array, a type, a written null, a value no known field has), which the codec reports as JSONLITE004 and keeps the
    // member for. The condition is the named argument Condition when it is written (whatever it is), else a single enum
    // constructor argument; with neither, the attribute means Always. Never is a decision (None), not an absence.
    private static IgnoreKind? Declared(
        IPropertySymbol declaration, ImmutableArray<string> names, SeenMembersCache cache)
    {
        if (First(declaration, names, cache) is not { } attribute) return null;
        var named = attribute.NamedArguments.FirstOrDefault(a => a.Key == "Condition");
        TypedConstant condition;
        if (named.Key is not null) condition = named.Value;
        else if (attribute.ConstructorArguments is [{ Kind: TypedConstantKind.Enum } only]) condition = only;
        else return IgnoreKind.Always;
        if (condition.Kind is TypedConstantKind.Array or TypedConstantKind.Error || condition.IsNull
            || condition.Value is null)
            return null;
        return cache.KindOf(condition.Type!, condition.Value);
    }

    // The properties the codec writes for a type, inherited ones too, in the order it writes them (json.lite's
    // Planner.ResolveSlots and TakeIgnoredSlots): an override chain is one slot, read at its root declaration; the
    // slots of the most derived type come first; a slot an ignore attribute drops, one a member of a more derived type
    // hides and one with no public getter are not written; and a member that takes a dropped member's JSON name is
    // written in that member's place.
    internal static IEnumerable<IPropertySymbol> InWriteOrder(
        INamedTypeSymbol type, Compilation compilation, ImmutableArray<string> names, SeenMembersCache cache,
        Func<IPropertySymbol, string> spelled)
    {
        var declared = new List<IPropertySymbol>();
        for (var current = type; current is not null; current = current.BaseType)
            declared.AddRange(current.GetMembers().OfType<IPropertySymbol>().Where(IsCandidate));
        var exposed = new Dictionary<ISymbol, IPropertySymbol>(SymbolEqualityComparer.Default);
        foreach (var property in declared)
        {
            var slot = Chain(property).Last();
            if (!exposed.ContainsKey(slot)) exposed.Add(slot, property);
        }

        var placed = new List<IPropertySymbol?>();
        var dropped = new Dictionary<string, int>(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var root in declared.Where(p => !p.IsOverride))
        {
            if (!seen.Add(root.Name) || Hidden(type, exposed[root], compilation)) continue;
            Place(root, spelled(root), Ignore(exposed[root], names, cache), placed, dropped);
        }

        return placed.OfType<IPropertySymbol>();
    }

    private static void Place(
        IPropertySymbol root, string name, IgnoreKind ignore, List<IPropertySymbol?> placed,
        Dictionary<string, int> dropped)
    {
        if (ignore == IgnoreKind.Always)
        {
            if (dropped.ContainsKey(name)) return;
            dropped.Add(name, placed.Count);
            placed.Add(null);
        }
        else if (root.GetMethod?.DeclaredAccessibility != Accessibility.Public) return;
        else if (dropped.TryGetValue(name, out var at) && placed[at] is null) placed[at] = root;
        else placed.Add(root);
    }

    // A member of the name in a more derived type, which the generated code would reach instead of the property.
    private static bool Hidden(INamedTypeSymbol type, IPropertySymbol declaration, Compilation compilation)
    {
        for (var current = type; !SymbolEqualityComparer.Default.Equals(current, declaration.ContainingType);
             current = current.BaseType!)
            if (current.GetMembers(declaration.Name)
                    .Any(member => compilation.IsSymbolAccessibleWithin(member, compilation.Assembly)))
                return true;
        return false;
    }

    // The properties a type definition declares itself that the codec writes and no ignore attribute always drops.
    internal static IEnumerable<IPropertySymbol> Written(
        INamedTypeSymbol type, ImmutableArray<string> names, SeenMembersCache cache) =>
        type.OriginalDefinition.GetMembers().OfType<IPropertySymbol>()
            .Where(p => IsReadable(p) && Ignore(p, names, cache) != IgnoreKind.Always);
}
