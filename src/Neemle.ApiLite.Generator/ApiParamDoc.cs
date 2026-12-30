using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Neemle.ApiLite.Generator;

internal sealed record ApiParamDoc(
    string Description,
    EquatableArray<string> Values,
    ApiParamVocabulary? ValuesFrom,
    ApiParamNumbers? NumbersFrom,
    int? MinLength,
    int? MaxLength,
    double? Minimum,
    double? Maximum,
    string? Format,
    bool Single,
    bool RendersVocabulary = false,
    string? DescriptionError = null)
{
    // The arguments written with something no generator can read, by name; null when all can be read.
    internal string? Unread { get; init; }

    internal bool HasValueConstraint =>
        !Values.IsDefaultOrEmpty || ValuesFrom is not null || MinLength.HasValue || MaxLength.HasValue
        || Minimum.HasValue || Maximum.HasValue || Format is not null;

    internal bool HasConstraint => HasValueConstraint || Single;

    internal bool HasCheckedConstraint =>
        !Values.IsDefaultOrEmpty || MinLength.HasValue || MaxLength.HasValue
        || Minimum.HasValue || Maximum.HasValue || Format is not null || Single;

    internal bool NeedsDescription =>
        !Values.IsDefaultOrEmpty || MinLength.HasValue || MaxLength.HasValue
        || Minimum.HasValue || Maximum.HasValue || Format is not null;

    internal EquatableArray<string> PublishedValues =>
        ValuesFrom is { Members: var members } ? members : Values;
}

internal sealed record ApiParamVocabulary(
    string TypeName, bool IsEnum, bool IsFlags, bool HasAliases, EquatableArray<string> Members);

internal sealed record ApiParamConstant(string Name, string? Text, string Kind, bool IsConstant);

internal sealed record ApiParamNumbers(string TypeName, EquatableArray<ApiParamConstant> Members)
{
    internal ApiParamConstant? Find(string name) =>
        Members.FirstOrDefault(m => string.Equals(m.Name, name, System.StringComparison.Ordinal));

    internal string Renderable()
    {
        var whole = Members.Where(m => m.Text is not null).Select(m => m.Name).ToList();
        return whole.Count == 0
            ? "it declares no whole-number constant at all"
            : "it declares these whole-number constants: " + string.Join(", ", whole);
    }
}

internal enum ApiParamCapacity
{
    None,
    Text,
    Number,
}

internal static class ApiParams
{
    internal const string AttributeName = "Neemle.ApiLite.ApiParamAttribute";

    internal static readonly ImmutableArray<string> KnownFormats =
        ImmutableArray.Create("uuid", "date", "date-time");

    internal static ApiParamDoc? Read(ISymbol p)
    {
        var a = p.GetAttributes().FirstOrDefault(x => x.ClassName() == AttributeName);
        if (a is null) return null;
        var written = a.ApplicationSyntaxReference;

        var description = a.ConstructorArguments.Length > 0 ? a.ConstructorArguments[0].Value as string ?? "" : "";
        var values = ImmutableArray<string>.Empty;
        ApiParamVocabulary? valuesFrom = null;
        ApiParamNumbers? numbersFrom = null;
        int? minLength = null, maxLength = null;
        double? minimum = null, maximum = null;
        string? format = null;
        var single = false;

        var readable = written is null ? a.NamedArguments : [.. a.NamedArguments.Where(x => !IsUnread(x.Value))];
        foreach (var n in readable)
        {
            switch (n.Key)
            {
                case "Values": values = Texts(n.Value); break;
                case "ValuesFrom": valuesFrom = Vocabulary(n.Value.Value); break;
                case "NumbersFrom":
                    numbersFrom = n.Value.Value switch
                    {
                        INamedTypeSymbol named => ReadNumbers(named),
                        ITypeSymbol other => new ApiParamNumbers(
                            other.ToDisplayString(), ImmutableArray<ApiParamConstant>.Empty),
                        _ => new ApiParamNumbers("", ImmutableArray<ApiParamConstant>.Empty),
                    };
                    break;
            }
            // A second switch: a switch over seven or more strings is compiled to a hash of the key, a way into each
            // case that no key written in a source reaches on its own.
            switch (n.Key)
            {
                case "MinLength": minLength = n.Value.Value as int?; break;
                case "MaxLength": maxLength = n.Value.Value as int?; break;
                case "Minimum": minimum = n.Value.Value as double?; break;
                case "Maximum": maximum = n.Value.Value as double?; break;
                case "Format": format = n.Value.Value as string; break;
                case "Single": single = n.Value.Value is true; break;
            }
        }

        var (rendered, renders, unrenderable) = RenderDescription(description, valuesFrom, numbersFrom);
        return new ApiParamDoc(
            rendered, values, valuesFrom, numbersFrom, minLength, maxLength, minimum, maximum, format, single,
            renders, unrenderable)
        {
            Unread = written is null ? null : Unreadable(a, (AttributeSyntax)written.GetSyntax()),
        };
    }

    // A constant another generator supplies is an error value here, and a type it supplies an error type. Read
    // skips such an argument of a declaration in source, and the declaration is reported: nothing is checked as
    // empty and nothing left out. A referenced declaration is not reported, so it is read as it stands.
    private static string? Unreadable(AttributeData a, AttributeSyntax written)
    {
        // A description of an unknown type fails the constructor, and then no argument at all is given.
        if (written.ArgumentList is { Arguments.Count: var count }
            && count > a.ConstructorArguments.Length + a.NamedArguments.Length)
            return "an argument";

        var names = string.Join(", ", a.ConstructorArguments.Where(IsUnread).Select(_ => "Description")
            .Concat(a.NamedArguments.Where(x => IsUnread(x.Value)).Select(x => x.Key)));
        return names.Length == 0 ? null : names;
    }

    private static bool IsUnread(TypedConstant value) => value.Kind switch
    {
        TypedConstantKind.Error => true,
        TypedConstantKind.Array => !value.IsNull && value.Values.Any(IsUnread),
        TypedConstantKind.Type => value.Value is ITypeSymbol { TypeKind: TypeKind.Error },
        _ => false,
    };

    internal const string VocabularyPlaceholder = "values";

    private const string EscapeHint =
        ". A description that has to SHOW a brace — because the value it describes is JSON — writes '{{' for one "
        + "literal '{'; a '}' needs no escape, because only '{' opens anything";

    private static (string Text, bool Renders, string? Error) RenderDescription(
        string declared, ApiParamVocabulary? vocabulary, ApiParamNumbers? numbers)
    {
        if (numbers is { TypeName.Length: 0 })
            return (declared, false,
                "NumbersFrom was declared without naming a type. It is read as a declaration rather than "
                + "ignored, because a key written and left empty is the shape every other member of this "
                + "attribute family is built to refuse — name the type that owns the constant this "
                + "description renders, or remove the key");

        if (declared.IndexOf('{') < 0)
            return (declared, false, numbers is { } unused ? NothingRendered(unused) : null);

        var text = new StringBuilder();
        var renders = false;
        var rendersNumber = false;
        for (var i = 0; i < declared.Length; i++)
        {
            if (declared[i] != '{')
            {
                text.Append(declared[i]);
                continue;
            }

            if (i + 1 < declared.Length && declared[i + 1] == '{')
            {
                text.Append('{');
                i++;
                continue;
            }

            var close = declared.IndexOf('}', i + 1);
            if (close < 0)
                return (declared, false, Unrenderable(
                    "the '{' at index " + N(i) + " is never closed" + EscapeHint, numbers));

            var named = declared.Substring(i + 1, close - i - 1).Trim();
            if (named.Length == 0)
                return (declared, false, Unrenderable(
                    "the placeholder at index " + N(i) + " names nothing", numbers));

            if (named == VocabularyPlaceholder)
            {
                if (numbers is { } shadowing && shadowing.Find(VocabularyPlaceholder) is not null)
                    return (declared, true,
                        "'{" + VocabularyPlaceholder + "}' at index " + N(i) + " is the RESERVED vocabulary "
                        + "placeholder, and NumbersFrom names '" + shadowing.TypeName + "', which declares a "
                        + "member spelt '" + VocabularyPlaceholder + "' as well. One placeholder cannot render "
                        + "both the ValuesFrom member names and that constant, and which of the two this "
                        + "sentence meant would be settled by a precedence rule its reader cannot see. Rename "
                        + "the member, or render the constant from a type that does not shadow the reserved word");

                if (vocabulary is not { Members.IsDefaultOrEmpty: false } readable)
                    return (declared, true,
                        "'{" + VocabularyPlaceholder + "}' at index " + N(i) + " renders the member names of the "
                        + "type declared as ValuesFrom, and this parameter declares no readable one — so the "
                        + "placeholder would reach the caller as its own braces. Name the enum that owns this "
                        + "parameter's vocabulary, or write the values into the prose and accept that a member "
                        + "added to the enum will not reach this sentence");

                text.Append(string.Join("|", readable.Members));
                renders = true;
                i = close;
                continue;
            }

            if (numbers is not { } source)
                return (declared, false, Unrenderable(
                    "the placeholder '{" + named + "}' at index " + N(i) + " names no vocabulary" + EscapeHint,
                    numbers));

            if (source.Find(named) is not { } member)
                return (declared, false,
                    "'{" + named + "}' at index " + N(i) + " names no member of '" + source.TypeName
                    + "', the type declared as NumbersFrom — " + source.Renderable() + ". A placeholder renders "
                    + "the value a member already HOLDS, so a name nothing owns would reach the caller as its "
                    + "own braces");

            if (!member.IsConstant)
                return (declared, false,
                    "'{" + named + "}' at index " + N(i) + " names '" + source.TypeName + "." + named
                    + "', which is " + member.Kind + " rather than a compile-time constant. This sentence is "
                    + "rendered while the code is being compiled, so only a value that already exists then can "
                    + "be written into it. Declare it const, or write the number into the prose and accept that "
                    + "it is then checked by nothing");

            if (member.Text is null)
                return (declared, false, member.Kind == "string"
                    ? "'{" + named + "}' at index " + N(i) + " names the const string '" + source.TypeName + "."
                      + named + "'. A string constant already concatenates into this declaration with '+', and "
                      + "the language folds that for you — this placeholder exists for the constants it will "
                      + "NOT fold, and a second way to say what '+' already says is one more thing to keep in "
                      + "step. Write the concatenation"
                    : "'{" + named + "}' at index " + N(i) + " names '" + source.TypeName + "." + named
                      + "', which is a " + member.Kind + " constant. Only a WHOLE NUMBER is rendered here: a "
                      + "string constant already concatenates into this declaration, and every other kind has "
                      + "no single spelling this sentence could commit to that its reader would be able to see");

            text.Append(member.Text);
            rendersNumber = true;
            i = close;
        }

        if (numbers is { } declaredSource && !rendersNumber)
            return (text.ToString(), renders, NothingRendered(declaredSource));

        return (text.ToString(), renders, null);
    }

    private static string NothingRendered(ApiParamNumbers numbers) =>
        "NumbersFrom names '" + numbers.TypeName + "', and this description renders no constant from it. The "
        + "key has exactly one effect — it tells a '{Name}' placeholder in this description where to read the "
        + "number — so a source nothing names publishes nothing, while reading at this declaration as though "
        + "the sentence were derived from that type. Write '{Name}' where the number belongs, or drop the key";

    private static string Unrenderable(string what, ApiParamNumbers? numbers) =>
        what + ". A '{' opens a placeholder naming a VOCABULARY this parameter declares — write '{"
        + VocabularyPlaceholder + "}', which renders the member names of the type declared as ValuesFrom, "
        + "joined with '|'"
        + (numbers is { } source
            ? ", or the name of a whole-number constant on '" + source.TypeName + "', the type declared as "
              + "NumbersFrom — " + source.Renderable()
            : ", or, when the parameter declares a NumbersFrom, the name of a whole-number constant on that "
              + "type")
        + ". Nothing else is rendered here, and a description that opens no placeholder is published as its "
        + "own bytes";

    private static ApiParamNumbers ReadNumbers(INamedTypeSymbol type)
    {
        var members = ImmutableArray.CreateBuilder<ApiParamConstant>();
        var seen = new HashSet<string>(System.StringComparer.Ordinal);
        foreach (var m in type.GetMembers())
        {
            if (!seen.Add(m.Name)) continue;
            switch (m)
            {
                case IFieldSymbol { HasConstantValue: true } constant:
                    members.Add(new ApiParamConstant(
                        constant.Name, Whole(constant.ConstantValue), constant.Type.ToDisplayString(), true));
                    break;
                case IFieldSymbol field:
                    members.Add(new ApiParamConstant(
                        field.Name, null, field.IsStatic ? "a static field" : "an instance field", false));
                    break;
                case IPropertySymbol property:
                    members.Add(new ApiParamConstant(property.Name, null, "a property", false));
                    break;
                case IMethodSymbol { MethodKind: MethodKind.Ordinary } method:
                    members.Add(new ApiParamConstant(method.Name, null, "a method", false));
                    break;
                default:
                    seen.Remove(m.Name);
                    break;
            }
        }
        return new ApiParamNumbers(type.ToDisplayString(), members.ToImmutable());
    }

    private static string? Whole(object? value) => value switch
    {
        sbyte v => v.ToString(CultureInfo.InvariantCulture),
        byte v => v.ToString(CultureInfo.InvariantCulture),
        short v => v.ToString(CultureInfo.InvariantCulture),
        ushort v => v.ToString(CultureInfo.InvariantCulture),
        int v => v.ToString(CultureInfo.InvariantCulture),
        uint v => v.ToString(CultureInfo.InvariantCulture),
        long v => v.ToString(CultureInfo.InvariantCulture),
        ulong v => v.ToString(CultureInfo.InvariantCulture),
        _ => null,
    };

    internal static ImmutableArray<string> Texts(TypedConstant array) =>
        array.Values.IsDefaultOrEmpty ? [] : [.. array.Values.Select(v => v.Value as string ?? "")];

    internal static ApiParamVocabulary Vocabulary(object? declared) => declared switch
    {
        INamedTypeSymbol named => ReadVocabulary(named),
        ITypeSymbol other => new ApiParamVocabulary(
            other.ToDisplayString(), false, false, false, ImmutableArray<string>.Empty),
        _ => new ApiParamVocabulary("", false, false, false, ImmutableArray<string>.Empty),
    };

    internal static bool Admits(ApiParamVocabulary vocabulary) => Violation(
        new ApiParamDoc("", ImmutableArray<string>.Empty, vocabulary, null, null, null, null, null, null, false),
        ApiParamCapacity.Text, false) is null;

    private static ApiParamVocabulary ReadVocabulary(INamedTypeSymbol type)
    {
        var members = type.TypeKind != TypeKind.Enum
            ? []
            : type.GetMembers().OfType<IFieldSymbol>()
                .Where(f => f.HasConstantValue)
                .OrderBy(f => Ordinal(f.ConstantValue))
                .ToList();

        return new ApiParamVocabulary(
            type.ToDisplayString(),
            type.TypeKind == TypeKind.Enum,
            type.GetAttributes().Any(a => a.ClassName() == "System.FlagsAttribute"),
            members.Select(f => f.ConstantValue).Distinct().Count() != members.Count,
            members.Select(f => f.Name).ToImmutableArray());
    }

    // The value of an enum member as an unsigned number: a negative one wraps, so members sort as the underlying type
    // stores them.
    private static ulong Ordinal(object? constant) =>
        constant is ulong whole ? whole : unchecked((ulong)Convert.ToInt64(constant, CultureInfo.InvariantCulture));

    internal static ApiParamCapacity CapacityOf(string kind, string? queryType, string typeFull)
    {
        // A route token is text to a generated check only when the action receives it as a string: a number, a date or a
        // flag is parsed before the check, so a constraint on text would not compile against it.
        if (kind == "route")
            return typeFull is "System.Guid" or "System.Guid?" || queryType is not (null or "string")
                ? ApiParamCapacity.None
                : ApiParamCapacity.Text;
        if (kind != "query") return ApiParamCapacity.None;
        return queryType switch
        {
            "string" or "multi" => ApiParamCapacity.Text,
            "int" or "long" or "double" or "float" or "decimal" => ApiParamCapacity.Number,
            _ => ApiParamCapacity.None,
        };
    }

    internal static string? Violation(ApiParamDoc doc, ApiParamCapacity capacity, bool bindsMultiple)
    {
        if (doc.Unread is { } unread)
            return unread + " holds a value the generator cannot read, such as a constant another source "
                + "generator writes, which a generator does not see; write each value as a literal or a const "
                + "that is not generated, and name only types that are not generated";

        var text = !doc.Values.IsDefaultOrEmpty || doc.ValuesFrom is not null
            || doc.MinLength.HasValue || doc.MaxLength.HasValue || doc.Format is not null;
        var number = doc.Minimum.HasValue || doc.Maximum.HasValue;

        if (doc.ValuesFrom is { } vocabulary)
        {
            if (vocabulary.TypeName.Length == 0)
                return "ValuesFrom was declared without naming a type. It is read as a declaration rather "
                    + "than ignored, because a key written and left empty is the shape every other member "
                    + "of this attribute family is built to refuse — name the enum that owns this "
                    + "parameter's vocabulary, or remove the key";

            if (vocabulary.IsFlags)
                return "ValuesFrom names '" + vocabulary.TypeName + "', which is [Flags]. A flags enum "
                    + "accepts COMBINATIONS of its members, so the published enumeration would list fewer "
                    + "values than the type admits and the document would refuse in writing what the server "
                    + "accepts. Name a plain enum, or publish the combinations explicitly with Values and "
                    + "describe them";

            if (!vocabulary.IsEnum)
                return "ValuesFrom names '" + vocabulary.TypeName + "', which is not an enum. The key exists "
                    + "to read a vocabulary off a type's MEMBERS, and only an enum has the kind of members "
                    + "that are values a caller can send — name the enum that owns this vocabulary, or list "
                    + "the values with Values and describe them";

            if (vocabulary.HasAliases)
                return "ValuesFrom names '" + vocabulary.TypeName + "', in which two members share one "
                    + "underlying value. Both names would be published, and only one of them is what the "
                    + "value converts BACK to — so the other is a value the document offers and the "
                    + "round-trip parse (OrmEnum.TryParseExact) refuses. Give each member its own value, "
                    + "or drop the alias";

            if (vocabulary.Members.IsDefaultOrEmpty)
                return "ValuesFrom names '" + vocabulary.TypeName + "', an enum with no members, so the "
                    + "published enumeration would be empty and no value a caller could send would satisfy "
                    + "it. Declare the members on the enum, or drop the key until it has some";

            if (!doc.Values.IsDefaultOrEmpty)
                return "Values and ValuesFrom both declare what this parameter accepts, and two vocabularies "
                    + "for one parameter is a question with no answer. Keep ValuesFrom, which reads the set "
                    + "off the type that owns it, and delete the hand-written list — a second enumeration is "
                    + "checked against renames but not against additions, which is the drift the type-keyed "
                    + "form exists to remove";
        }

        if (doc.DescriptionError is { } unrenderable)
            return "the description cannot be rendered: " + unrenderable;

        if (doc.Single && !bindsMultiple)
            return "Single says the parameter accepts at most ONE occurrence, and this parameter cannot "
                + "accept more than one in the first place — its type binds a single value, so the "
                + "declaration would publish nothing new and guard nothing. Declare it on an "
                + "IReadOnlyList<string> query parameter, which is the only shape that carries every "
                + "occurrence a caller sent, or drop it";

        if (text && capacity != ApiParamCapacity.Text)
            return "Values/ValuesFrom/MinLength/MaxLength/Format describe TEXT, and this parameter does not bind as "
                + "text — declare them on a string, a string? or an IReadOnlyList<string> parameter, or "
                + "drop them. A value whose CLR type already refuses the wrong shape needs no restatement";

        if (number && capacity != ApiParamCapacity.Number)
            return "Minimum/Maximum describe a NUMBER, and this parameter does not bind as one — declare "
                + "them on an int, long, double, float or decimal parameter (nullable or not), or drop them";

        if (doc.Format is { } f && !KnownFormats.Contains(f))
            return "Format '" + f + "' has no check behind it. The vocabulary is closed to "
                + string.Join(", ", KnownFormats) + " precisely so that a published format is one the "
                + "generated endpoint verifies; add the shape here together with the parse that enforces it";

        foreach (var d in new[] { doc.Minimum, doc.Maximum })
            if (d is { } v && (double.IsNaN(v) || double.IsInfinity(v)))
                return "Minimum/Maximum must be finite numbers — NaN and infinity describe no bound a "
                    + "caller could satisfy or violate, and neither is expressible in JSON Schema";

        if (doc.Description.Trim().Length == 0)
        {
            if (!doc.HasConstraint)
                return "the declaration says nothing — no description, and nothing it constrains. An "
                    + "attribute that publishes no documentation and enforces no rule is a no-op wearing "
                    + "the shape of a guarantee; write the description, declare a constraint, or remove it";

            if (doc.NeedsDescription)
                return "the description is empty, and this declaration constrains what VALUES are accepted. "
                    + "A caller told only that a value was refused, and never what the accepted ones mean, "
                    + "cannot act on it — describe the parameter. Arity (Single) and a type-keyed vocabulary "
                    + "(ValuesFrom) are the facts that may stand without prose, because neither states "
                    + "anything a caller would have to be told about separately";
        }

        return null;
    }


    internal static string DescriptionJson(ApiParamDoc? doc) =>
        doc is null || doc.Description.Length == 0 ? "" : ",\"description\":" + J(doc.Description);

    internal static string SchemaKeywordsJson(ApiParamDoc? doc, string? queryType = null)
    {
        if (doc is null) return "";
        var sb = new StringBuilder();
        if (doc.Format is { } f) sb.Append(",\"format\":").Append(J(f));
        if (!doc.PublishedValues.IsDefaultOrEmpty)
            sb.Append(",\"enum\":[").Append(string.Join(",", doc.PublishedValues.Select(J))).Append(']');
        if (doc.MinLength is { } mn) sb.Append(",\"minLength\":").Append(N(mn));
        if (doc.MaxLength is { } mx) sb.Append(",\"maxLength\":").Append(N(mx));
        if (doc.Minimum is { } mi) sb.Append(",\"minimum\":").Append(NumericBounds.Named(queryType, mi));
        if (doc.Maximum is { } ma) sb.Append(",\"maximum\":").Append(NumericBounds.Named(queryType, ma));
        return sb.ToString();
    }


    internal static string Repeated(string name) =>
        name + " was supplied more than once and takes a single value. Which occurrence wins is not "
        + "defined, and a later occurrence would silently override what an earlier one asked for — so this "
        + "is refused rather than guessed.";

    internal static string FormatProse(string format) => format switch
    {
        "uuid" => "a UUID",
        "date" => "a date in yyyy-MM-dd form",
        "date-time" => "an ISO-8601 date-time",
        _ => "of the form " + format,
    };


    private static string J(string s)
    {
        var sb = new StringBuilder("\"");
        foreach (var c in s)
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                default:
                    if (c < ' ' || c == '\u007f')
                        sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    else sb.Append(c);
                    break;
            }
        return sb.Append('"').ToString();
    }

    private static string N(int v) => v.ToString(CultureInfo.InvariantCulture);
}
