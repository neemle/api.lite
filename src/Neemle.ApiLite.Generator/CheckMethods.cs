using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Neemle.ApiLite.Generator;

internal static class CheckMethods
{
    internal const string BoolForm = "bool";
    internal const string TextForm = "text";

    private const string Forms = "'static bool M(T)' or 'static string? M(T)'";

    private const int NameShown = 60;

    private const string DeepNote = " (its chain of base classes is deeper than the limit the search stops at)";

    private static readonly SymbolDisplayFormat Shown = SymbolDisplayFormat.MinimallyQualifiedFormat;

    private static readonly SymbolDisplayFormat Full = SymbolDisplayFormat.FullyQualifiedFormat;

    private sealed record WrittenCheck(INamedTypeSymbol? Holder, string? Name, bool Explicit, CheckRefusal? Refusal);

    private sealed record Context(IAssemblySymbol From, string? WrittenIn);

    internal static MethodResolution Resolve(ValidationSite site)
    {
        var written = Written(site);
        var context = new Context(
            site.From,
            SymbolEqualityComparer.Default.Equals(site.Declared.ContainingAssembly, site.From)
                ? null
                : site.Declared.ContainingAssembly.Name);
        var refusal = written.Refusal ?? HolderRefusal(written, context);
        if (refusal is not null) return MethodResolution.Refused(refusal);
        var candidates = Candidates(written.Holder!, written.Name!);
        refusal = Spelling(written, candidates, context) ?? Lookup(written, candidates, context)
            ?? MethodRefusal(candidates[0], site, context);
        return refusal is not null
            ? MethodResolution.Refused(refusal)
            : new MethodResolution(
                null,
                [written.Holder!.ToDisplayString(Full), Escaped(written.Name!),
                    candidates[0].ReturnType.SpecialType == SpecialType.System_Boolean ? BoolForm : TextForm]);
    }

    private static CheckRefusal? Spelling(WrittenCheck written, List<IMethodSymbol> candidates, Context context)
    {
        if (candidates.Count == 0 || Unspelled(written.Holder!, written.Name!) is not { } why) return null;
        return new CheckRefusal(
            why + ", so the generated code cannot call the method by name",
            Attribute(
                context,
                "Declare " + Forms + " in source on a type of this assembly and name it with "
                + "Check(typeof(YourType), nameof(YourType.Method))"));
    }

    private static string? Unspelled(INamedTypeSymbol holder, string name)
    {
        if (!Identifier(name)) return $"the method name {Literal(name)} is not a C# identifier";
        var parts = Parts(holder).Take(CheckParameter.Limit + 1).ToList();
        return parts.Count <= CheckParameter.Limit && parts.All(Identifier)
            ? null
            : $"the holder type {Literal(string.Join(".", Enumerable.Reverse(parts)))} is not named by C# identifiers "
              + $"(or is nested more than {CheckParameter.Limit} levels deep)";
    }

    private static bool Identifier(string name) => SyntaxFacts.IsValidIdentifier(name)
        && !name.Any(character => char.GetUnicodeCategory(character) == UnicodeCategory.Format);

    private static IEnumerable<string> Parts(INamedTypeSymbol holder)
    {
        foreach (var type in ValidatorAccess.Enclosing(holder)) yield return type.Name;
        for (var space = holder.ContainingNamespace; space is { IsGlobalNamespace: false };
            space = space.ContainingNamespace)
            yield return space.Name;
    }

    private static string Literal(string text) =>
        "\"" + string.Concat((text.Length > NameShown ? text[..NameShown] : text).Select(Printable))
        + (text.Length > NameShown ? "..." : "") + "\"";

    private static string Printable(char character) =>
        character is '"' or '\\' || char.IsControl(character) || char.IsSurrogate(character)
        || char.GetUnicodeCategory(character) == UnicodeCategory.Format
            ? "\\u" + ((int)character).ToString("x4", CultureInfo.InvariantCulture)
            : character.ToString();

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

    private static WrittenCheck Named(INamedTypeSymbol holder, string written, bool explicitHolder)
    {
        var name = written.StartsWith('@') ? written[1..] : written;
        return string.IsNullOrWhiteSpace(name)
            ? Early("the method name is empty", "Pass the method as nameof(Method), or its name in a string")
            : new WrittenCheck(holder, name, explicitHolder, null);
    }

    private static WrittenCheck Early(string why, string remedy) =>
        new(null, null, false, new CheckRefusal(why, remedy));

    private static string Elsewhere(Context context) =>
        $"The attribute is written in the referenced assembly '{context.WrittenIn}', so it can only be fixed there";

    private static string Attribute(Context context, string remedy) =>
        context.WrittenIn is null ? remedy : Elsewhere(context);

    private static string OfMethod(IMethodSymbol method, Context context, string remedy)
    {
        if (SymbolEqualityComparer.Default.Equals(method.ContainingAssembly, context.From)) return remedy;
        return context.WrittenIn is not null
            ? Elsewhere(context)
            : $"The method is in the referenced assembly '{method.ContainingAssembly.Name}': declare a method of that "
              + "form in source on a type of this assembly and name it with Check(typeof(YourType), "
              + "nameof(YourType.Method)), or change it there";
    }

    private static CheckRefusal? HolderRefusal(WrittenCheck written, Context context)
    {
        var holder = written.Holder!;
        var shown = holder.ToDisplayString(Shown);
        if (holder.TypeKind is not (TypeKind.Class or TypeKind.Struct or TypeKind.Interface))
            return new CheckRefusal(
                $"'{shown}' is not a class, a struct or an interface",
                Attribute(context, "Name the class, struct or interface that declares the method"));
        if (Generic(holder))
            return new CheckRefusal(
                $"'{shown}' is a generic type, or nested in one, and a call cannot name it without its arguments",
                Attribute(
                    context,
                    "Declare the method in a type that is not generic, and name it with "
                    + "Check(typeof(Holder), nameof(Method))"));
        return written.Explicit ? Unreachable(holder, context) : null;
    }

    private static string? Hidden(INamedTypeSymbol type, IAssemblySymbol from) =>
        ValidatorAccess.Unnameable(type) ?? (Reachable(type, from) ? null : "it is internal to another assembly");

    private static CheckRefusal? Unreachable(INamedTypeSymbol holder, Context context)
    {
        var hidden = Hidden(holder, context.From);
        if (hidden is null) return null;
        return new CheckRefusal(
            $"'{holder.ToDisplayString(Shown)}' cannot be named from the generated code: {hidden}",
            Hide(holder, Attribute(context, "Name a type that is public or internal and not nested in a private one")));
    }

    private static string Hide(INamedTypeSymbol type, string remedy) =>
        ValidatorAccess.Unnameable(type) is null
            ? $"Have the assembly '{type.ContainingAssembly.Name}' make the type public, or grant InternalsVisibleTo "
              + "to this assembly"
            : remedy;

    private static bool Reachable(INamedTypeSymbol type, IAssemblySymbol from) =>
        ValidatorAccess.Enclosing(type).All(enclosing => Reaches(enclosing, from));

    private static bool Generic(INamedTypeSymbol type) =>
        ValidatorAccess.Enclosing(type).Any(enclosing => enclosing.Arity > 0);

    private static bool Reaches(ISymbol symbol, IAssemblySymbol from) => symbol.DeclaredAccessibility switch
    {
        Accessibility.Public => true,
        Accessibility.Internal or Accessibility.ProtectedOrInternal =>
            symbol.ContainingAssembly.GivesAccessTo(from),
        _ => false,
    };

    private static List<IMethodSymbol> Candidates(INamedTypeSymbol holder, string name) =>
        [.. CheckParameter.Hierarchy(holder).SelectMany(type => type.GetMembers(name)).OfType<IMethodSymbol>()
            .Where(member => member.MethodKind == MethodKind.Ordinary)
            .DistinctBy(method => string.Join(",", method.Parameters.Select(Identity)))];

    private static string Identity(IParameterSymbol parameter) =>
        parameter.RefKind + " " + parameter.Type.ToDisplayString(Full);

    private static CheckRefusal? Lookup(WrittenCheck written, List<IMethodSymbol> candidates, Context context)
    {
        if (candidates.Count == 0) return NotFound(written, context);
        var method = candidates[0];
        if (candidates.Count > 1)
            return new CheckRefusal(
                $"'{written.Name}' names {candidates.Count} methods, and a call could pick another than the "
                + "one meant",
                OfMethod(method, context, "Keep one method of that name, or give the others another name"));
        if (!method.IsStatic)
            return new CheckRefusal(
                $"'{written.Name}' is an instance method", OfMethod(method, context, "Make it static"));
        return !method.IsAbstract && !method.IsVirtual
            ? null
            : new CheckRefusal(
                $"'{written.Name}' is a static abstract or static virtual member, which cannot be called by the "
                + "name of its type",
                OfMethod(
                    method, context,
                    "Declare a static method with a body, not abstract and not virtual, and name that"));
    }

    private static CheckRefusal NotFound(WrittenCheck written, Context context)
    {
        var holder = written.Holder!;
        var name = written.Name!;
        var shown = holder.ToDisplayString(Shown);
        if (CheckParameter.Deeper(holder))
            return new CheckRefusal(
                $"no method named '{name}' was found on '{shown}' or within {CheckParameter.Limit} base types above "
                + "it, and its chain of base classes is deeper than that limit",
                Attribute(
                    context, "Name the type that declares the method with Check(typeof(Holder), nameof(Method))"));
        if (name.Contains('.'))
            return Qualified(name, shown, context);
        return SymbolEqualityComparer.Default.Equals(holder.ContainingAssembly, context.From)
            ? new CheckRefusal(
                $"no method named '{name}' is declared on '{shown}'",
                "Declare " + Forms + $" named '{name}' on '{shown}' in source: a method written by another "
                + "source generator is not visible to this one, so it must be declared in source")
            : Referenced(name, holder, context);
    }

    private static CheckRefusal Referenced(string name, INamedTypeSymbol holder, Context context)
    {
        var assembly = holder.ContainingAssembly.Name;
        var remedies = $"if the method is internal or protected internal, have the assembly '{assembly}' grant "
            + "InternalsVisibleTo to this one; if it is private, protected or private protected, make it public in "
            + $"'{assembly}' (InternalsVisibleTo does not help those)";
        return new CheckRefusal(
            $"no method named '{name}' is visible on '{holder.ToDisplayString(Shown)}', which is declared in the "
            + $"referenced assembly '{assembly}' and is read through its public members only: the method is not "
            + "there, or it is not public",
            context.WrittenIn is null
                ? $"Fix the name if it is a typo; {remedies}; or declare " + Forms + $" named '{name}' in source on a "
                  + "type of this assembly and name that type with Check(typeof(YourType), nameof(YourType.Method))"
                : Elsewhere(context) + $": fix the name there if it is a typo; {remedies}");
    }

    private static CheckRefusal Qualified(string name, string shown, Context context)
    {
        var parts = name.Split('.');
        var why = $"no method named '{name}' is declared on '{shown}': a method name holds no '.'";
        return parts.Any(string.IsNullOrEmpty)
            ? new CheckRefusal(why, Attribute(context, "Name the method with a dot-free identifier, as nameof(Method)"))
            : new CheckRefusal(
                why,
                Attribute(
                    context,
                    $"Write Check(typeof({name[..name.LastIndexOf('.')]}), nameof({name})) to name a method of "
                    + "another type"));
    }

    private static CheckRefusal? MethodRefusal(IMethodSymbol method, ValidationSite site, Context context) =>
        Access(method, context) ?? Signature(method, context) ?? Accepting(method, site.Type, context)
        ?? Message(method, site.Attribute, context);

    private static CheckRefusal? Access(IMethodSymbol method, Context context)
    {
        if (Generic(method.ContainingType))
            return new CheckRefusal(
                $"'{method.Name}' is declared in the generic type '{method.ContainingType.ToDisplayString(Shown)}'",
                OfMethod(method, context, "Declare the method in a type that is not generic"));
        if (ValidatorAccess.ObsoleteError(method))
            return new CheckRefusal(
                NotAccessible(method, "it is obsolete as an error"),
                OfMethod(method, context, "Take the error flag off its [Obsolete], or name another method"));
        if (!Reaches(method, context.From))
            return new CheckRefusal(NotAccessible(method, $"it is {Words(method)}"), Reach(method, context));
        return Hidden(method.ContainingType, context.From) is { } hidden
            ? new CheckRefusal(
                NotAccessible(method, $"it is in a type that cannot be named: {hidden}"),
                Hide(
                    method.ContainingType,
                    OfMethod(
                        method, context,
                        "Move it to a type that is not private, protected or file-local, and name that type with "
                        + "Check(typeof(Type), nameof(Method))")))
            : null;
    }

    private static string NotAccessible(IMethodSymbol method, string why) =>
        $"'{method.Name}' is not accessible from the generated code ({why})";

    private static string Reach(IMethodSymbol method, Context context)
    {
        if (SymbolEqualityComparer.Default.Equals(method.ContainingAssembly, context.From))
            return "Make it public or internal";
        var assembly = method.ContainingAssembly.Name;
        return method.DeclaredAccessibility is Accessibility.Internal or Accessibility.ProtectedOrInternal
            ? $"Have the assembly '{assembly}' grant InternalsVisibleTo to this one, or make it public there"
            : $"Make it public in the assembly '{assembly}': InternalsVisibleTo does not help a private, protected or "
              + "private protected member";
    }

    private static string Words(IMethodSymbol method) => method.DeclaredAccessibility switch
    {
        Accessibility.Private => "private",
        Accessibility.Protected => "protected",
        Accessibility.ProtectedAndInternal => "private protected",
        _ => "internal to another assembly",
    };

    private static CheckRefusal? Signature(IMethodSymbol method, Context context)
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
            OfMethod(
                method, context,
                "Change it to " + Forms + " with one parameter that is not ref, out or in, and no type parameters"));
    }

    private static string Parameter(IParameterSymbol parameter) =>
        (parameter.RefKind == RefKind.None ? "" : parameter.RefKind.ToString().ToLowerInvariant() + " ")
        + parameter.Type.ToDisplayString(Shown);

    private static CheckRefusal? Accepting(IMethodSymbol method, ITypeSymbol member, Context context)
    {
        var parameter = method.Parameters[0].Type;
        if (ValidationRules.ContainsTypeParameter(member) || CheckParameter.Accepts(parameter, member))
            return null;
        var shown = member.ToDisplayString(Shown);
        return new CheckRefusal(
            $"the parameter of '{method.Name}' is '{parameter.ToDisplayString(Shown)}', which does not accept a value "
            + $"of type '{shown}'" + (CheckParameter.Deeper(member) ? DeepNote : ""),
            OfMethod(
                method, context,
                $"Declare the parameter as '{shown}', as a base class or an interface of it, or as object"));
    }

    private static CheckRefusal? Message(IMethodSymbol method, AttributeData attribute, Context context) =>
        method.ReturnType.SpecialType == SpecialType.System_String
        && ValidationKind.Named(attribute, ValidationKind.ErrorMessageName) is not null
        && ValidationTexts.Check(ValidationKinds.Check, attribute) is null
            ? new CheckRefusal(
                $"ErrorMessage is set, but '{method.Name}' returns the text itself, so the method owns the message",
                Attribute(context, "Remove ErrorMessage, or name a method that returns bool"))
            : null;
}
