using System.Text;

namespace Neemle.ApiLite.Tests;

// QA APIL-270, throwaway: every route and query shape the generator binds, one action each. Uses nothing the PR adds,
// so it compiles against the base generator too.
internal static class QaMatrix
{
    internal static readonly string[] Types =
    [
        "string", "string?", "bool", "bool?", "int", "int?", "long", "long?", "double", "double?", "float", "float?",
        "decimal", "decimal?", "DateTime", "DateTime?", "DateOnly", "DateOnly?", "Guid", "Guid?",
    ];

    private static IEnumerable<string> Rules(string type)
    {
        var bare = type.TrimEnd('?');
        yield return "";
        if (bare == "string")
        {
            yield return "MinLength = 2, MaxLength = 4";
            yield return "Format = \"uuid\"";
            yield return "Values = new[] { \"a\", \"b\" }";
            yield return "ValuesFrom = typeof(Phase)";
        }
        else if (bare is "int" or "double" or "float")
        {
            yield return "Minimum = 1, Maximum = 9";
            yield return "Minimum = -0.5";
            yield return "Maximum = 1.1";
        }
        else if (bare is "long" or "decimal")
        {
            yield return "Minimum = 1, Maximum = 9";
            yield return "Maximum = 9007199254740993d";
            yield return "Minimum = -1e40, Maximum = 1e40";
        }
    }

    internal sealed record Row(string Name, string Kind, string Type, string Rule);

    // One action for each kind, type and rule, on the route, on the query, and as the list of texts.
    internal static readonly IReadOnlyList<Row> Rows = Make().ToList();

    private static IEnumerable<Row> Make()
    {
        var n = 0;
        foreach (var kind in new[] { "route", "query" })
            foreach (var type in Types)
                foreach (var rule in Rules(type))
                    yield return new Row("A" + n++, kind, type, rule);
        foreach (var type in new[] { "IReadOnlyList<string>", "IReadOnlyList<string>?" })
            foreach (var rule in new[]
            {
                "", "Single = true", "MaxLength = 3", "Single = true, Values = new[] { \"a\", \"b\" }",
                "MinLength = 2, Format = \"uuid\"",
            })
                yield return new Row("A" + n++, "query", type, rule);
    }

    internal static string Actions(ICollection<string> left)
    {
        var code = new StringBuilder();
        foreach (var row in Rows.Where(r => !left.Contains(r.Name)))
        {
            var doc = row.Rule.Length == 0 ? "" : $"[ApiParam(\"v\", {row.Rule})] ";
            var route = row.Kind == "route" ? $"m/{row.Name}/{{v}}" : $"m/{row.Name}";
            code.AppendLine(
                $"    [Get(\"{route}\")] public Task<IResult> {row.Name}({doc}{row.Type} v) => Show.As(v);");
        }

        return code.ToString();
    }

    // Shapes beside the matrix: casing, keywords, the caller, the token and several parameters in one action.
    internal const string Extra = """
            [Get("x/case/{V}")] public Task<IResult> CaseRoute(int v) => Show.As(v);
            [Get("x/user/guid")] public Task<IResult> UserGuid([CurrentUser] Guid user) => Show.As(user);
            [Get("x/user/text")] public Task<IResult> UserText([CurrentUser] string user) => Show.As(user);
            [Get("x/user/two")] public Task<IResult> UserTwo([CurrentUser] Guid user, [CurrentUser] string other) =>
                Show.As(other + user);
            [Get("x/pat")] public Task<IResult> Pat([CurrentPat] Token? token) => Show.As(token);
            [Get("x/mixed/{id}/{n}")]
            public Task<IResult> Mixed(
                [ApiParam("q", MinLength = 1)] string q, Guid id, [CurrentUser] Guid user, double? ratio,
                long n, [CurrentPat] Token? token,
                [ApiParam("tags", Single = true)] IReadOnlyList<string> tags, DateOnly day, [ApiParam("l", Minimum = 1, Maximum = 9)] int limit = 5) =>
                Show.As(q + "," + id + "," + user + "," + ratio + "," + n + "," + tags.Count + "," + day.DayNumber
                    + "," + limit);
        """;

    internal const string Keyword =
        "[Get(\"x/kw/{class}\")] public Task<IResult> Keyword(int @class, string @event, int? @lock) => Show.As(@class);";

    internal static string Fixture(string extra = "", ICollection<string>? left = null) => $$"""
        #nullable enable
        using System;
        using System.Collections.Generic;
        using System.Globalization;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Microsoft.Extensions.Primitives;
        using Neemle.ApiLite;

        namespace Fx;

        public sealed class Token
        {
            public string Name { get; set; } = "";
            public override string ToString() => Name;
        }

        public enum Phase { Open, Closed }

        public static class Limits { public const int Top = 40; }

        public sealed class Sent
        {
            private readonly Dictionary<string, StringValues> values = new(StringComparer.OrdinalIgnoreCase);
            public void Add(string name, string?[] texts) => values[name] = new StringValues(texts);
            public StringValues this[string name] => values.TryGetValue(name, out var held) ? held : StringValues.Empty;
            public bool TryGetValue(string name, out StringValues held) => values.TryGetValue(name, out held);
            public string Text(string name) => this[name].ToString();
        }

        public static class Show
        {
            public static Task<IResult> As(object? value) => Task.FromResult(Results.Text(Say(value), "text/plain"));

            private static string Say(object? value) => value switch
            {
                null => "null",
                DateTime at => at.Ticks + "/" + at.Kind,
                DateOnly day => day.DayNumber.ToString(CultureInfo.InvariantCulture),
                IReadOnlyList<string> many => "[" + string.Join("|", many) + "]",
                IFormattable number => number.ToString(null, CultureInfo.InvariantCulture),
                _ => value.ToString()!,
            };
        }

        [ApiController]
        public sealed class Args
        {
        {{Actions(left ?? [])}}
        {{Extra}}
        {{extra}}
        }
        """;
}
