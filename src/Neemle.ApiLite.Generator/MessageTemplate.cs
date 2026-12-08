using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Neemle.ApiLite.Generator;

// The placeholders a message template may hold. A flag set, so the set a rule allows is one argument.
[Flags]
internal enum TemplatePlaceholder
{
    None = 0,
    Name = 1,
    Field = 2,
    Min = 4,
    Max = 8,
    Values = 16,
    Pattern = 32,
    All = Name | Field | Min | Max | Values | Pattern,
}

internal enum TemplateErrorKind
{
    UnknownPlaceholder,
    Unbalanced,
    EmptyBraces,
    FormatSpecifier,
}

// A refusal of a template: its kind, the index of the brace it is about, and, for a placeholder the template cannot
// hold, the text between the braces.
internal readonly struct TemplateError(TemplateErrorKind kind, int position, string? placeholder)
{
    internal TemplateErrorKind Kind { get; } = kind;

    internal int Position { get; } = position;

    internal string? Placeholder { get; } = placeholder;
}

// One piece of a template: literal text (Placeholder is None) or a placeholder.
internal readonly struct TemplateSegment(TemplatePlaceholder placeholder, string text)
{
    internal TemplatePlaceholder Placeholder { get; } = placeholder;

    internal string Text { get; } = text;
}

internal readonly struct ParsedTemplate(IReadOnlyList<TemplateSegment> segments, TemplateError? error)
{
    internal IReadOnlyList<TemplateSegment> Segments { get; } = segments;

    internal TemplateError? Error { get; } = error;
}

// What a template folds to. A number is any IFormattable the caller holds (a long, a double), written with the
// invariant culture, so a template reads the same on every machine that builds it.
internal readonly struct TemplateValues
{
    internal string? Name { get; init; }

    internal IFormattable? Min { get; init; }

    internal IFormattable? Max { get; init; }

    internal IReadOnlyList<string>? Values { get; init; }

    internal string? Pattern { get; init; }

    internal string Fold(TemplatePlaceholder placeholder) => placeholder switch
    {
        TemplatePlaceholder.Name => Given(Name, nameof(Name)),
        TemplatePlaceholder.Min => Number(Min, nameof(Min)),
        TemplatePlaceholder.Max => Number(Max, nameof(Max)),
        TemplatePlaceholder.Values => string.Join(", ", Given(Values, nameof(Values))),
        TemplatePlaceholder.Pattern => Given(Pattern, nameof(Pattern)),
        _ => throw new ArgumentOutOfRangeException(nameof(placeholder), placeholder, "the placeholder is not folded"),
    };

    private static string Number(IFormattable? value, string name) =>
        Given(value, name).ToString(null, CultureInfo.InvariantCulture);

    private static T Given<T>(T? value, string name) where T : class =>
        value ?? throw new InvalidOperationException($"the template holds {{{name}}} and no value was given for it");
}

// The message template language of a validation rule (APIL-72). {Name} is the C# member name, {Field} the wire path,
// {Min} {Max} {Values} {Pattern} the rule's arguments; {{ and }} are a brace. No format specifier, no whitespace inside
// braces. Pure and build-time: Parse checks a template against the placeholders a rule allows, Resolve folds every
// placeholder but {Field} into text, once. {Field} stays a segment because under a [Valid] collection its path holds a
// run-time index. The text is not escaped here: the output that carries it owns that.
internal static class MessageTemplate
{
    internal static ParsedTemplate Parse(string template, TemplatePlaceholder allowed) =>
        new Reader(template, allowed).Run();

    internal static IReadOnlyList<TemplateSegment> Resolve(
        IReadOnlyList<TemplateSegment> segments, TemplateValues values)
    {
        var resolved = new List<TemplateSegment>();
        var text = new StringBuilder();
        foreach (var segment in segments)
        {
            if (segment.Placeholder == TemplatePlaceholder.Field)
            {
                Flush(text, resolved);
                resolved.Add(segment);
            }
            else
            {
                text.Append(segment.Placeholder == TemplatePlaceholder.None
                    ? segment.Text
                    : values.Fold(segment.Placeholder));
            }
        }
        Flush(text, resolved);
        return resolved;
    }

    private static void Flush(StringBuilder text, List<TemplateSegment> segments)
    {
        if (text.Length == 0) return;
        segments.Add(new TemplateSegment(TemplatePlaceholder.None, text.ToString()));
        text.Clear();
    }

    private sealed class Reader(string template, TemplatePlaceholder allowed)
    {
        private readonly List<TemplateSegment> _segments = new();
        private readonly StringBuilder _literal = new();
        private int _at;

        internal ParsedTemplate Run()
        {
            while (_at < template.Length)
            {
                var error = template[_at] switch { '{' => Open(), '}' => Close(), _ => Plain() };
                if (error is not null) return new ParsedTemplate(Array.Empty<TemplateSegment>(), error);
            }
            Flush(_literal, _segments);
            return new ParsedTemplate(_segments, null);
        }

        private TemplateError? Plain()
        {
            _literal.Append(template[_at++]);
            return null;
        }

        private TemplateError? Close()
        {
            if (_at + 1 < template.Length && template[_at + 1] == '}') return Brace('}');
            return new TemplateError(TemplateErrorKind.Unbalanced, _at, null);
        }

        private TemplateError? Open()
        {
            if (_at + 1 < template.Length && template[_at + 1] == '{') return Brace('{');
            var end = template.AsSpan(_at + 1).IndexOfAny('{', '}');
            if (end < 0) return new TemplateError(TemplateErrorKind.Unbalanced, _at, null);
            end += _at + 1;
            if (template[end] == '{') return new TemplateError(TemplateErrorKind.Unbalanced, end, null);
            return Placeholder(template.Substring(_at + 1, end - _at - 1), end);
        }

        private TemplateError? Brace(char brace)
        {
            _literal.Append(brace);
            _at += 2;
            return null;
        }

        private TemplateError? Placeholder(string content, int end)
        {
            if (content.Length == 0) return new TemplateError(TemplateErrorKind.EmptyBraces, _at, null);
            if (content.Contains(':')) return new TemplateError(TemplateErrorKind.FormatSpecifier, _at, content);
            var placeholder = Known(content);
            if (placeholder == TemplatePlaceholder.None || (allowed & placeholder) == 0)
                return new TemplateError(TemplateErrorKind.UnknownPlaceholder, _at, content);
            Flush(_literal, _segments);
            _segments.Add(new TemplateSegment(placeholder, content));
            _at = end + 1;
            return null;
        }

        private static TemplatePlaceholder Known(string name) => name switch
        {
            "Name" => TemplatePlaceholder.Name,
            "Field" => TemplatePlaceholder.Field,
            "Min" => TemplatePlaceholder.Min,
            "Max" => TemplatePlaceholder.Max,
            "Values" => TemplatePlaceholder.Values,
            "Pattern" => TemplatePlaceholder.Pattern,
            _ => TemplatePlaceholder.None,
        };
    }
}
