using System;
using System.Globalization;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal sealed record TextProblem(string Part, string Why);

internal static class ValidationTexts
{
    private const int Shown = 40;

    internal static TextProblem? Check(ValidationKind kind, AttributeData attribute) =>
        Template(kind, ValidationKind.Named(attribute, ValidationKind.ErrorMessageName))
        ?? Code(ValidationKind.Named(attribute, ValidationKind.CodeName));

    private static TextProblem? Template(ValidationKind kind, string? text)
    {
        if (text is null) return null;
        if (string.IsNullOrWhiteSpace(text))
            return new TextProblem(ValidationKind.ErrorMessageName, "the text is empty or only white space");
        return MessageTemplate.Parse(text, kind.Allowed).Error is { } error
            ? new TextProblem(ValidationKind.ErrorMessageName, Describe(error, text, kind.Allowed))
            : null;
    }

    private static TextProblem? Code(string? code) =>
        code is null || ValidCode(code)
            ? null
            : new TextProblem(
                ValidationKind.CodeName, "the code " + Quote(code) + " does not match ^[A-Za-z][A-Za-z0-9_.-]*$");

    private static bool ValidCode(string code) =>
        code.Length > 0 && IsLetter(code[0]) && code.All(c => IsLetter(c) || IsRest(c));

    private static bool IsRest(char c) => c is >= '0' and <= '9' or '_' or '.' or '-';

    private static bool IsLetter(char c) => c is >= 'A' and <= 'Z' or >= 'a' and <= 'z';

    private static string Describe(TemplateError error, string text, TemplatePlaceholder allowed) => error.Kind switch
    {
        TemplateErrorKind.UnknownPlaceholder => "the placeholder " + Quote("{" + error.Placeholder + "}")
            + " is not one this attribute takes (" + Names(allowed) + ")",
        TemplateErrorKind.Unbalanced => "the brace " + Quote(text[error.Position].ToString())
            + " at position " + error.Position.ToString(CultureInfo.InvariantCulture) + " has no partner",
        TemplateErrorKind.EmptyBraces => "the braces at position "
            + error.Position.ToString(CultureInfo.InvariantCulture) + " are empty",
        _ => "the placeholder " + Quote("{" + error.Placeholder + "}") + " has a format specifier",
    };

    private static string Names(TemplatePlaceholder allowed) => string.Join(", ", Enum
        .GetValues(typeof(TemplatePlaceholder)).Cast<TemplatePlaceholder>()
        .Where(p => p != TemplatePlaceholder.None && p != TemplatePlaceholder.All && allowed.HasFlag(p)));

    private static string Quote(string text)
    {
        var quoted = new StringBuilder("'");
        foreach (var c in text.Take(Shown)) quoted.Append(Plain(c) ? c.ToString() : Escape(c));
        return quoted.Append(text.Length > Shown ? "...'" : "'").ToString();
    }

    private static bool Plain(char c) => char.GetUnicodeCategory(c) is not (UnicodeCategory.Control
        or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator or UnicodeCategory.Format
        or UnicodeCategory.Surrogate or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned);

    private static string Escape(char c) => "\\u" + ((int)c).ToString("X4", CultureInfo.InvariantCulture);
}
