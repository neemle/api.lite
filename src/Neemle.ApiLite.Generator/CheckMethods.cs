using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Neemle.ApiLite.Generator;

internal static class CheckMethods
{
    internal const string BoolForm = "bool";
    internal const string TextForm = "text";

    private const string Forms = "'static bool M(T)' or 'static string? M(T)'";

    private const string DeepNote = " (its chain of base classes is deeper than the limit the search stops at)";

    private static readonly SymbolDisplayFormat Shown = SymbolDisplayFormat.MinimallyQualifiedFormat;

    private static readonly SymbolDisplayFormat Full = SymbolDisplayFormat.FullyQualifiedFormat;

    private sealed record WrittenCheck(INamedTypeSymbol? Holder, string? Name, bool Explicit, CheckRefusal? Refusal);

    internal static MethodResolution Resolve(ValidationSite site)
    {
        var written = Written(site);
        var refusal = written.Refusal ?? HolderRefusal(written, site.From);
        if (refusal is not null) return MethodResolution.Refused(refusal);
        var candidates = Candidates(written.Holder!, written.Name!);
        refusal = Lookup(written, candidates, site.From) ?? MethodRefusal(candidates[0], site);
        return refusal is not null
            ? MethodResolution.Refused(refusal)
            : new MethodResolution(
                null,
                [written.Holder!.ToDisplayString(Full), Escaped(written.Name!),
                    candidates[0].ReturnType.SpecialType == SpecialType.System_Boolean ? BoolForm : TextForm]);
    }

    private static string Escaped(string name) =>
        SyntaxFacts.IsReservedKeyword(SyntaxFacts.GetKeywordKind(name)) ? "@" + name : name;

    private static WrittenCheck Written(ValidationSite site) => site.Attribute.ConstructorArguments switch
    {
        [{ Value: string name }] => Named(site.Declared.ContainingType, name, false),
        [{ Value: INamedTypeSymbol holder }, { Value: string name }] => Named(holder, name, true),
        [_, { Value: string }] => Early(
            "the holder type is not a class, a struct or an interface that can be named",
            "Name the class, struct or interface that declares the method"),
        _ => Early("the attribute is not written with a method name", "Write [Check(nameof(Method))]"),
    };

    private static WrittenCheck Named(INamedTypeSymbol holder, string name, bool explicitHolder) =>
        string.IsNullOrWhiteSpace(name)
            ? Early("the method name is empty", "Pass the method as nameof(Method), or its name in a string")
            : new WrittenCheck(holder, name, explicitHolder, null);

    private static WrittenCheck Early(string why, string remedy) =>
        new(null, null, false, new CheckRefusal(why, remedy));

    private static CheckRefusal? HolderRefusal(WrittenCheck written, IAssemblySymbol from)
    {
        var holder = written.Holder!;
        var shown = holder.ToDisplayString(Shown);
        if (holder.TypeKind is not (TypeKind.Class or TypeKind.Struct or TypeKind.Interface))
            return new CheckRefusal(
                $"'{shown}' is not a class, a struct or an interface",
                "Name the class, struct or interface that declares the method");
        if (Generic(holder))
            return new CheckRefusal(
                $"'{shown}' is a generic type, or nested in one, and a call cannot name it without its arguments",
                "Declare the method in a type that is not generic, and name it with "
                + "Check(typeof(Holder), nameof(Method))");
        return written.Explicit ? Unreachable(holder, from) : null;
    }

    private static string? Hidden(INamedTypeSymbol type, IAssemblySymbol from) =>
        ValidatorAccess.Unnameable(type) ?? (Reachable(type, from) ? null : "it is internal to another assembly");

    private static CheckRefusal? Unreachable(INamedTypeSymbol holder, IAssemblySymbol from)
    {
        var hidden = Hidden(holder, from);
        return hidden is null
            ? null
            : new CheckRefusal(
                $"'{holder.ToDisplayString(Shown)}' cannot be named from the generated code: {hidden}",
                "Name a public or internal type of this assembly, or one whose assembly grants it InternalsVisibleTo");
    }

    private static bool Reachable(INamedTypeSymbol type, IAssemblySymbol from) =>
        ValidatorAccess.Enclosing(type).All(enclosing => Reaches(enclosing, from));

    private static bool Generic(INamedTypeSymbol type) =>
        ValidatorAccess.Enclosing(type).Any(enclosing => enclosing.Arity > 0);

    private static bool Reaches(ISymbol symbol, IAssemblySymbol from) => symbol.DeclaredAccessibility switch
    {
        Accessibility.Public => true,
        Accessibility.Internal or Accessibility.ProtectedOrInternal =>
            SymbolEqualityComparer.Default.Equals(symbol.ContainingAssembly, from)
            || symbol.ContainingAssembly.GivesAccessTo(from),
        _ => false,
    };

    private static List<IMethodSymbol> Candidates(INamedTypeSymbol holder, string name) =>
        [.. CheckParameter.Hierarchy(holder).SelectMany(type => type.GetMembers(name)).OfType<IMethodSymbol>()
            .Where(member => member.MethodKind == MethodKind.Ordinary)
            .DistinctBy(method => string.Join(",", method.Parameters.Select(Identity)))];

    private static string Identity(IParameterSymbol parameter) =>
        parameter.RefKind + " " + parameter.Type.ToDisplayString(Full);

    private static CheckRefusal? Lookup(WrittenCheck written, List<IMethodSymbol> candidates, IAssemblySymbol from)
    {
        if (candidates.Count == 0) return NotFound(written, from);
        if (candidates.Count > 1)
            return new CheckRefusal(
                $"'{written.Name}' names {candidates.Count} methods, and a call could pick another than the "
                + "one meant",
                "Keep one method of that name, or give the others another name");
        if (!candidates[0].IsStatic)
            return new CheckRefusal($"'{written.Name}' is an instance method", "Make it static");
        return candidates[0] is { IsAbstract: false, IsVirtual: false }
            ? null
            : new CheckRefusal(
                $"'{written.Name}' is a static abstract or static virtual member, which cannot be called by the "
                + "name of its type",
                "Declare a static method with a body, not abstract and not virtual, and name that");
    }

    private static CheckRefusal NotFound(WrittenCheck written, IAssemblySymbol from)
    {
        var holder = written.Holder!;
        var name = written.Name!;
        var shown = holder.ToDisplayString(Shown);
        if (CheckParameter.Deeper(holder))
            return new CheckRefusal(
                $"no method named '{name}' was found on '{shown}' or within {CheckParameter.Limit} base types above "
                + "it, and its chain of base classes is deeper than that limit",
                "Name the type that declares the method with Check(typeof(Holder), nameof(Method))");
        if (name.Contains('.'))
            return Qualified(name, shown);
        if (!SymbolEqualityComparer.Default.Equals(holder.ContainingAssembly, from))
            return new CheckRefusal(
                $"no method named '{name}' is visible on '{shown}', which is declared in the referenced assembly "
                + $"'{holder.ContainingAssembly.Name}' and is read through its public members only",
                $"Make '{name}' public in that assembly, or declare " + Forms + $" named '{name}' in source on a "
                + "type of this assembly (a method written by another source generator is not visible either)");
        return new CheckRefusal(
            $"no method named '{name}' is declared on '{shown}'",
            "Declare " + Forms + $" named '{name}' on '{shown}' in source: a method written by another "
            + "source generator is not visible to this one, so it must be declared in source");
    }

    private static CheckRefusal Qualified(string name, string shown)
    {
        var cut = name.LastIndexOf('.');
        return new CheckRefusal(
            $"no method named '{name}' is declared on '{shown}': a method name holds no '.'",
            $"Write Check(typeof({name[..cut]}), nameof({name})) to name a method of another type");
    }

    private static CheckRefusal? MethodRefusal(IMethodSymbol method, ValidationSite site) =>
        Access(method, site.From) ?? Signature(method) ?? Accepting(method, site.Type)
        ?? Message(method, site.Attribute);

    private static CheckRefusal? Access(IMethodSymbol method, IAssemblySymbol from)
    {
        if (Generic(method.ContainingType))
            return new CheckRefusal(
                $"'{method.Name}' is declared in the generic type '{method.ContainingType.ToDisplayString(Shown)}'",
                "Declare the method in a type that is not generic");
        if (Reaches(method, from) && Hidden(method.ContainingType, from) is null
            && !ValidatorAccess.ObsoleteError(method))
            return null;
        return new CheckRefusal(
            $"'{method.Name}' is not accessible from the generated code (it is {Words(method.DeclaredAccessibility)}, "
            + "in a hidden type, or obsolete as an error)",
            "Make it public or internal in a type the generated code can name; an internal member of another assembly "
            + "needs InternalsVisibleTo");
    }

    private static string Words(Accessibility accessibility) => accessibility switch
    {
        Accessibility.Private => "private",
        Accessibility.Protected => "protected",
        Accessibility.ProtectedAndInternal => "private protected",
        Accessibility.Public => "public",
        _ => "internal",
    };

    private static CheckRefusal? Signature(IMethodSymbol method)
    {
        var returns = method.ReturnType.SpecialType;
        if (method is { Arity: 0, ReturnsByRef: false, ReturnsByRefReadonly: false }
            && method.Parameters is [{ RefKind: RefKind.None }]
            && returns is SpecialType.System_Boolean or SpecialType.System_String)
            return null;
        var parameters = string.Join(", ", method.Parameters.Select(Parameter));
        return new CheckRefusal(
            $"'{method.Name}' is declared as '{method.ReturnType.ToDisplayString(Shown)} {method.Name}"
            + (method.Arity > 0 ? "<>" : "") + $"({parameters})', not as {Forms}",
            "Change it to " + Forms + " with one parameter that is not ref, out or in, and no type parameters");
    }

    private static string Parameter(IParameterSymbol parameter) =>
        (parameter.RefKind == RefKind.None ? "" : parameter.RefKind.ToString().ToLowerInvariant() + " ")
        + parameter.Type.ToDisplayString(Shown);

    private static CheckRefusal? Accepting(IMethodSymbol method, ITypeSymbol member)
    {
        var parameter = method.Parameters[0].Type;
        if (ValidationRules.ContainsTypeParameter(member) || CheckParameter.Accepts(parameter, member))
            return null;
        var shown = member.ToDisplayString(Shown);
        return new CheckRefusal(
            $"the parameter of '{method.Name}' is '{parameter.ToDisplayString(Shown)}', which does not accept a value "
            + $"of type '{shown}'" + (CheckParameter.Deeper(member) ? DeepNote : ""),
            $"Declare the parameter as '{shown}', as a base class or an interface of it, or as object");
    }

    private static CheckRefusal? Message(IMethodSymbol method, AttributeData attribute) =>
        method.ReturnType.SpecialType == SpecialType.System_String
        && ValidationKind.Named(attribute, ValidationKind.ErrorMessageName) is not null
        && ValidationTexts.Check(ValidationKinds.Check, attribute) is null
            ? new CheckRefusal(
                $"ErrorMessage is set, but '{method.Name}' returns the text itself, so the method owns the message",
                "Remove ErrorMessage, or return bool and keep it")
            : null;
}
