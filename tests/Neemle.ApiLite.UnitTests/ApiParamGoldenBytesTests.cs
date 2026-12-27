using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-152 (APIL-72 L25a): what [ApiParam] does today, written down before L25 produces these checks from the rule
// model: the check statements of the endpoint and of the MCP wrapper, the refusal of the compiled endpoint and the
// parameter nodes of the served document. A statement is compared token by token (layout is not pinned), and a string
// literal by its value.
[Trait("Layer", "Unit")]
public sealed class ApiParamGoldenBytesTests
{
    private const string Source = """
        using System;
        using System.Collections.Generic;
        using System.Threading.Tasks;
        using Neemle.ApiLite;

        namespace Pin
        {
            public sealed record Done(string Seen);

            public static class DoneView
            {
                public static string Render(Done done) => done.Seen;
            }

            public enum Phase { Open, Closed }

            public static class Limits
            {
                public const int Top = 40;
            }

            [ApiController("pin")]
            public sealed class PinController
            {
                private static Task<Outcome<Done>> Saw(string seen) =>
                    Task.FromResult(Outcome<Done>.Ok(new Done("ran:" + seen)));

                [Get("formats")]
                [McpTool("t.a_formats", Description = "formats", Mask = "Refused", View = typeof(DoneView))]
                public Task<Outcome<Done>> Formats(
                    [ApiParam("d", Format = "uuid")] string? id,
                    [ApiParam("d", Format = "date")] string? day,
                    [ApiParam("d", Format = "date-time")] string? at) => Saw("formats");

                [Get("text/{key}")]
                [McpTool("t.b_text", Description = "text", Mask = "Refused", View = typeof(DoneView))]
                public Task<Outcome<Done>> Text(
                    [ApiParam("d", MinLength = 2, MaxLength = 4)] string key,
                    [ApiParam("d", Values = new[] { "open", "closed" })] string? word,
                    [ApiParam("d", MinLength = 2, MaxLength = 3)] string name,
                    [ApiParam("d", MinLength = 1, MaxLength = 3)] IReadOnlyList<string> tags,
                    [ApiParam("d", Values = new[] { "a", "b" }, Single = true)] IReadOnlyList<string> one) =>
                    Saw("text");

                [Get("order")]
                [McpTool("t.c_order", Description = "order", Mask = "Refused", View = typeof(DoneView))]
                public Task<Outcome<Done>> Order(
                    [ApiParam("d", Format = "uuid", Values = new[] { "00000000-0000-0000-0000-000000000001", "x" },
                        MinLength = 40, MaxLength = 2)] string? both,
                    [ApiParam("d", Minimum = 5, Maximum = 2)] int? range) => Saw("order");

                [Get("escape")]
                [McpTool("t.d_escape", Description = "escape", Mask = "Refused", View = typeof(DoneView))]
                public Task<Outcome<Done>> Escape(
                    [ApiParam("d", Values = new[] { "a\"b\\c{d}", "e" })] string? raw,
                    [ApiParam("d", ValuesFrom = typeof(Phase))] string? phase,
                    [ApiParam("at most {Top}", NumbersFrom = typeof(Limits))] int? page) => Saw("escape");

                [Get("count")]
                [McpTool("t.e_count", Description = "count", Mask = "Refused", View = typeof(DoneView))]
                public Task<Outcome<Done>> Count(
                    [ApiParam("d", Minimum = 2, Maximum = 4)] int count,
                    [ApiParam("d", Minimum = 2, Maximum = 4)] int? most,
                    [ApiParam("d", Minimum = 0.5, Maximum = 1.5)] double? ratio) => Saw("count");

                // The wrapper binds no long, float or decimal, so these are endpoints only.
                [Get("wide")]
                public Task<Outcome<Done>> Wide(
                    [ApiParam("d", Minimum = 2, Maximum = 4)] long? big,
                    [ApiParam("d", Minimum = 0.5, Maximum = 1.1)] float? part,
                    [ApiParam("d", Minimum = 1, Maximum = 9.070368868759527)] decimal? money) => Saw("wide");
            }

            [McpToolHost]
            public partial class PinMcp : McpHost;
        }
        """;

    private const string Checks = "global::Neemle.ApiLite.ApiParamChecks";

    private const string Wire = "global::Neemle.ApiLite.McpWire";

    private const string Uuid = "7b3f2f0e-1111-4222-8333-444455556666";

    private const string FirstUuid = "00000000-0000-0000-0000-000000000001";

    // Written out here: a text taken from the generator would follow a change to it.
    private const string Twice =
        "one was supplied more than once and takes a single value. Which occurrence wins is not defined, and a later "
        + "occurrence would silently override what an earlier one asked for — so this is refused rather than guessed.";

    private static readonly Lazy<(Assembly Assembly, Compilation Output)> Built = new(() =>
    {
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("ApiParamPin", Source, GeneratorCompileHarness.PlatformReferences()),
            new BuildProperties(new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["build_property.ApiLiteJson"] = "jsonlite",
            }),
            new ApiGenerator(), new OpenApiGenerator(), new McpToolGenerator(), new JsonCodecGenerator());
        EndpointRuntimeHarness.AssertNoErrors("generator", run.Diagnostics);
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        System.Runtime.CompilerServices.RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        return (assembly, run.Output);
    });

    private static string Literal(string value) => SymbolDisplay.FormatLiteral(value, true);

    private static string Body(string message) =>
        "{\"error\":\"" + message.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"}";

    private static string Answered(string condition, string message) =>
        $"if ({condition}) {{ await Results.Text({Literal(Body(message))}, \"application/json\", null, 400)"
        + ".ExecuteAsync(ctx); return; }";

    private static string Returned(string condition, string message) =>
        $"if ({condition}) {{ return {Wire}.ToolError(__id, {Literal(message)}, {Wire}.BuildToolErrorEnvelope("
        + $"global::Neemle.ApiLite.OutcomeErrorKind.Validation, {Literal(message)})); }}";

    // One refusal of a parameter: its condition over the subject, and its text.
    private sealed record Refusal(string Condition, string Message);

    private static Refusal Format(string name, string format, string prose) =>
        new($"!{Checks}.IsFormat(__cv_{name}, \"{format}\")", $"{name} must be {prose}");

    private static Refusal Set(string name, params string[] values) =>
        new($"!{Checks}.InSet(__cv_{name}, new[] {{ {string.Join(", ", values.Select(Literal))} }})",
            $"{name} must be one of: {string.Join(", ", values)}");

    private static Refusal Shortest(string name, int length) =>
        new($"__cv_{name}.Length < {length}", $"{name} must be at least {length} characters");

    private static Refusal Longest(string name, int length) =>
        new($"__cv_{name}.Length > {length}", $"{name} must be at most {length} characters");

    private static Refusal Least(string name, string literal, string digits, bool cast = true) =>
        new($"{(cast ? "(double)" : "")}__cv_{name} < {literal}", $"{name} must be at least {digits}");

    private static Refusal Most(string name, string literal, string digits, bool cast = true) =>
        new($"{(cast ? "(double)" : "")}__cv_{name} > {literal}", $"{name} must be at most {digits}");

    private static string Answers(params Refusal[] refusals) =>
        string.Join(" ", refusals.Select(r => Answered(r.Condition, r.Message)));

    private static string Returns(params Refusal[] refusals) =>
        string.Join(" ", refusals.Select(r => Returned(r.Condition, r.Message)));

    private static string Required(string name, params Refusal[] refusals) =>
        $"{{ var __cv_{name} = {name}; {Answers(refusals)} }}";

    private static string Optional(string name, params Refusal[] refusals) =>
        $"if ({name} is {{ }} __cv_{name}) {{ {Answers(refusals)} }}";

    private static string Each(string name, params Refusal[] refusals) =>
        $"foreach (var __cv_{name} in {name}) {{ {Answers(refusals)} }}";

    private static string Bound(string name, string local, params Refusal[] refusals) =>
        $"{{ var __cs_{name} = {local}; if (__cs_{name} is {{ }} __cv_{name}) {{ {Returns(refusals)} }} }}";

    private static string Every(string name, string local, params Refusal[] refusals) =>
        $"if ({local} is {{ }}) {{ foreach (var __cv_{name} in {local}) {{ {Returns(refusals)} }} }}";

    // A comma before a closing brace is layout, so that token is dropped; a literal keeps its text.
    private static string Tokens(IEnumerable<SyntaxToken> tokens)
    {
        var all = tokens.ToArray();
        return string.Join(" ", all
            .Where((t, i) => !(t.IsKind(SyntaxKind.CommaToken) && i + 1 < all.Length
                && all[i + 1].IsKind(SyntaxKind.CloseBraceToken)))
            .Select(t => t.IsKind(SyntaxKind.StringLiteralToken) ? "«" + t.ValueText + "»" : t.Text));
    }

    private static string Expected(string statement) =>
        Tokens(SyntaxFactory.ParseStatement(statement).DescendantTokens());

    // The count test of a Single parameter, name.Count > 1 or name?.Count > 1, read from the syntax.
    private static bool IsSingleCount(ExpressionSyntax condition) =>
        condition is BinaryExpressionSyntax { Right: LiteralExpressionSyntax { Token.ValueText: "1" } } binary
        && binary.IsKind(SyntaxKind.GreaterThanExpression)
        && binary.Left is
            MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax, Name.Identifier.ValueText: "Count" }
            or ConditionalAccessExpressionSyntax
            {
                Expression: IdentifierNameSyntax,
                WhenNotNull: MemberBindingExpressionSyntax { Name.Identifier.ValueText: "Count" },
            };

    // A statement that holds a parameter to its constraints: the block of a bound value, the loop over a repeated one,
    // the test of a value that may be absent and the count of a Single parameter.
    private static bool IsCheck(StatementSyntax statement) => statement switch
    {
        BlockSyntax block => block.Statements.FirstOrDefault() is LocalDeclarationStatementSyntax first
            && first.Declaration.Variables[0].Identifier.Text is var local
            && (local.StartsWith("__cv_", StringComparison.Ordinal)
                || local.StartsWith("__cs_", StringComparison.Ordinal)),
        ForEachStatementSyntax each => each.Identifier.Text.StartsWith("__cv_", StringComparison.Ordinal),
        IfStatementSyntax test => IsSingleCount(test.Condition)
            || (test.Condition is IsPatternExpressionSyntax
                && test.DescendantTokens().Any(t => t.Text.StartsWith("__cv_", StringComparison.Ordinal))),
        _ => false,
    };

    private static string[] Emitted(string file)
    {
        var tree = Built.Value.Output.SyntaxTrees.Single(t => t.FilePath.EndsWith(file, StringComparison.Ordinal));
        var found = tree.GetRoot().DescendantNodes().OfType<StatementSyntax>().Where(IsCheck).ToHashSet();
        return [.. tree.GetRoot().DescendantNodes().OfType<StatementSyntax>()
            .Where(s => found.Contains(s) && !s.Ancestors().OfType<StatementSyntax>().Any(found.Contains))
            .Select(s => Tokens(s.DescendantTokens()))];
    }

    private static readonly Refusal[] Ordered =
    [
        Format("both", "uuid", "a UUID"), Set("both", FirstUuid, "x"), Shortest("both", 40), Longest("both", 2),
    ];

    [Fact(DisplayName = "[SEC][UC-026] the endpoint's check statements are pinned")]
    public void The_endpoint_checks_are_pinned()
    {
        string[] expected =
        [
            Optional("id", Format("id", "uuid", "a UUID")),
            Optional("day", Format("day", "date", "a date in yyyy-MM-dd form")),
            Optional("at", Format("at", "date-time", "an ISO-8601 date-time")),
            Required("key", Shortest("key", 2), Longest("key", 4)),
            Optional("word", Set("word", "open", "closed")),
            Required("name", Shortest("name", 2), Longest("name", 3)),
            Each("tags", Shortest("tags", 1), Longest("tags", 3)),
            Answered("one.Count > 1", Twice),
            Each("one", Set("one", "a", "b")),
            Optional("both", Ordered),
            Optional("range", Least("range", "5", "5"), Most("range", "2", "2")),
            Optional("raw", Set("raw", "a\"b\\c{d}", "e")),
            Required("count", Least("count", "2", "2"), Most("count", "4", "4")),
            Optional("most", Least("most", "2", "2"), Most("most", "4", "4")),
            Optional("ratio", Least("ratio", "0.5", "0.5"), Most("ratio", "1.5", "1.5")),
            Optional("big", Least("big", "2m", "2", false), Most("big", "4m", "4", false)),
            Optional("part", Least("part", "0.5F", "0.5"), Most("part", "1.1F", "1.1")),
            Optional("money", Least("money", "1m", "1", false),
                Most("money", "9.070368868759527m", "9.070368868759527", false)),
        ];

        Assert.Equal(expected.Select(Expected).ToArray(), Emitted("ApiLite.Endpoints.g.cs"));
    }

    [Fact(DisplayName = "[SEC][UC-026] the tool wrapper's check statements are pinned")]
    public void The_wrapper_checks_are_pinned()
    {
        string[] expected =
        [
            Bound("id", "__k0", Format("id", "uuid", "a UUID")),
            Bound("day", "__k1", Format("day", "date", "a date in yyyy-MM-dd form")),
            Bound("at", "__k2", Format("at", "date-time", "an ISO-8601 date-time")),
            Bound("key", "__b0", Shortest("key", 2), Longest("key", 4)),
            Bound("word", "__k1", Set("word", "open", "closed")),
            Bound("name", "__b2", Shortest("name", 2), Longest("name", 3)),
            Every("tags", "__k3", Shortest("tags", 1), Longest("tags", 3)),
            Returned("__k4?.Count > 1", Twice),
            Every("one", "__k4", Set("one", "a", "b")),
            Bound("both", "__k0", Ordered),
            Bound("range", "__k1", Least("range", "5", "5"), Most("range", "2", "2")),
            Bound("raw", "__k0", Set("raw", "a\"b\\c{d}", "e")),
            Bound("count", "__b0", Least("count", "2", "2"), Most("count", "4", "4")),
            Bound("most", "__k1", Least("most", "2", "2"), Most("most", "4", "4")),
            Bound("ratio", "__k2", Least("ratio", "0.5", "0.5"), Most("ratio", "1.5", "1.5")),
        ];

        Assert.Equal(expected.Select(Expected).ToArray(), Emitted("ApiLite.McpTools.g.cs"));
    }

    private static async Task<(int Status, string Body)> Call(string path, string query, string? key = null)
    {
        await using var services = EndpointRuntimeHarness.BaseServices(null).BuildServiceProvider();
        var endpoint = EndpointRuntimeHarness.Endpoints(Built.Value.Assembly, services)
            .Single(e => e.RoutePattern.RawText == "/api/v1/pin/" + path);
        var route = new Dictionary<string, string>();
        if (key is not null) route["key"] = key;
        var answer = await EndpointRuntimeHarness.InvokeAsync(
            endpoint, services, route, context => context.Request.QueryString = new QueryString(query));
        return (answer.StatusCode, answer.Text);
    }

    // The action ran: 200, and the answer holds what that action alone writes.
    private static void Ran(string action, (int Status, string Body) answer)
    {
        Assert.Equal(200, answer.Status);
        Assert.Contains("ran:" + action, answer.Body, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "[SEC][UC-026] a value at its bound, a canonical format and an absent optional value run "
                          + "the action")]
    [InlineData("formats", "")]
    [InlineData("formats", "?id=" + Uuid)]
    [InlineData("formats", "?day=2026-08-04")]
    [InlineData("formats", "?at=2026-08-04T10:00:00Z")]
    [InlineData("order", "")]
    [InlineData("escape", "")]
    [InlineData("escape", "?raw=a%22b%5Cc%7Bd%7D")]
    [InlineData("escape", "?phase=nope")]
    [InlineData("escape", "?page=4000")]
    [InlineData("count", "?count=2")]
    [InlineData("count", "?count=4&most=2&ratio=0.5")]
    [InlineData("count", "?count=2&most=4&ratio=1.5")]
    [InlineData("wide", "")]
    [InlineData("wide", "?big=2&part=0.5&money=1")]
    [InlineData("wide", "?big=4&part=1.1&money=9.070368868759527")]
    public async Task A_value_inside_runs(string path, string query) => Ran(path, await Call(path, query));

    [Theory(DisplayName = "[SEC][UC-026] a text at its length bound and a value of its set run the action")]
    [InlineData("ab", "?name=ab")]
    [InlineData("abcd", "?name=abc&word=open")]
    [InlineData("ab", "?name=ab&word=closed&tags=a&tags=abc&one=b")]
    public async Task A_text_inside_runs(string key, string query) =>
        Ran("text", await Call("text/{key}", query, key));

    [Theory(DisplayName = "[SEC][UC-026] a text outside its constraint is refused with the exact body")]
    [InlineData("a", "?name=ab", "key must be at least 2 characters")]
    [InlineData("abcde", "?name=ab", "key must be at most 4 characters")]
    [InlineData("ab", "?name=a", "name must be at least 2 characters")]
    [InlineData("ab", "?name=", "name must be at least 2 characters")]
    [InlineData("ab", "?name=abcd", "name must be at most 3 characters")]
    [InlineData("ab", "?name=ab&word=CLOSED", "word must be one of: open, closed")]
    [InlineData("ab", "?name=ab&word=%20open%20", "word must be one of: open, closed")]
    [InlineData("ab", "?name=ab&word=", "word must be one of: open, closed")]
    [InlineData("ab", "?name=ab&tags=a&tags=", "tags must be at least 1 characters")]
    [InlineData("ab", "?name=ab&tags=abcd", "tags must be at most 3 characters")]
    [InlineData("ab", "?name=ab&one=c", "one must be one of: a, b")]
    public async Task A_text_outside_is_refused(string key, string query, string message) =>
        Assert.Equal((400, "{\"error\":\"" + message + "\"}"), await Call("text/{key}", query, key));

    [Fact(DisplayName = "[SEC][UC-026] a Single parameter sent twice is refused before its values are checked")]
    public async Task A_single_parameter_sent_twice_is_refused() =>
        Assert.Equal(
            (400, "{\"error\":\"" + Twice + "\"}"),
            await Call("text/{key}", "?name=ab&one=c&one=c", "ab"));

    [Theory(DisplayName = "[SEC][UC-026] a number, a format or a set outside its constraint is refused with the "
                          + "exact body, and two broken constraints answer the first")]
    [InlineData("formats", "?id=nope", "id must be a UUID")]
    [InlineData("formats", "?day=nope", "day must be a date in yyyy-MM-dd form")]
    [InlineData("formats", "?at=nope", "at must be an ISO-8601 date-time")]
    [InlineData("order", "?both=nope", "both must be a UUID")]
    [InlineData("order", "?both=" + Uuid, "both must be one of: " + FirstUuid + ", x")]
    [InlineData("order", "?both=" + FirstUuid, "both must be at least 40 characters")]
    [InlineData("order", "?range=3", "range must be at least 5")]
    [InlineData("count", "?count=1", "count must be at least 2")]
    [InlineData("count", "?count=5", "count must be at most 4")]
    [InlineData("count", "?count=2&most=1", "most must be at least 2")]
    [InlineData("count", "?count=2&most=5", "most must be at most 4")]
    [InlineData("count", "?count=2&ratio=0.4", "ratio must be at least 0.5")]
    [InlineData("count", "?count=2&ratio=1.6", "ratio must be at most 1.5")]
    [InlineData("count", "?count=2&ratio=NaN", "query parameter 'ratio' must be a valid double")]
    [InlineData("count", "?count=2&most=x", "query parameter 'most' must be a valid int")]
    [InlineData("wide", "?big=1", "big must be at least 2")]
    [InlineData("wide", "?big=5", "big must be at most 4")]
    [InlineData("wide", "?part=0.4", "part must be at least 0.5")]
    [InlineData("wide", "?part=1.2", "part must be at most 1.1")]
    [InlineData("wide", "?part=NaN", "query parameter 'part' must be a valid float")]
    [InlineData("wide", "?money=0.9", "money must be at least 1")]
    [InlineData("wide", "?money=9.070368868759528", "money must be at most 9.070368868759527")]
    public async Task A_value_outside_is_refused(string path, string query, string message) =>
        Assert.Equal((400, Body(message)), await Call(path, query));

    [Fact(DisplayName = "[SEC][UC-026] a value of a set that holds a quote, a backslash and a brace is named with "
                        + "today's escaping")]
    public async Task A_set_with_marks_is_escaped() =>
        Assert.Equal(
            (400, """{"error":"raw must be one of: a\"b\\c{d}, e"}"""), await Call("escape", "?raw=nope"));

    private static string Node(string name, string place, bool required, string schema, string description = "d") =>
        "{\"name\":\"" + name + "\",\"in\":\"" + place + "\",\"description\":\"" + description + "\",\"required\":"
        + (required ? "true" : "false") + ",\"schema\":" + schema + "}";

    private static string Query(string name, string schema, bool required = false) =>
        Node(name, "query", required, schema);

    [Theory(DisplayName = "[SEC][UC-026] the served parameter nodes are pinned")]
    [InlineData("formats")]
    [InlineData("text/{key}")]
    [InlineData("order")]
    [InlineData("escape")]
    [InlineData("count")]
    [InlineData("wide")]
    public void The_parameter_nodes_are_pinned(string path)
    {
        string[] nodes = path switch
        {
            "formats" =>
            [
                Query("id", """{"type":"string","format":"uuid"}"""),
                Query("day", """{"type":"string","format":"date"}"""),
                Query("at", """{"type":"string","format":"date-time"}"""),
            ],
            "text/{key}" =>
            [
                Node("key", "path", true, """{"type":"string","minLength":2,"maxLength":4}"""),
                Query("word", """{"type":"string","enum":["open","closed"]}"""),
                Query("name", """{"type":"string","minLength":2,"maxLength":3}""", true),
                Query("tags", """{"type":"array","items":{"type":"string","minLength":1,"maxLength":3}}"""),
                Query("one", """{"type":"string","enum":["a","b"]}"""),
            ],
            "order" =>
            [
                Query("both", "{\"type\":\"string\",\"format\":\"uuid\",\"enum\":[\"" + FirstUuid
                    + "\",\"x\"],\"minLength\":40,\"maxLength\":2}"),
                Query("range", """{"type":"integer","minimum":5,"maximum":2}"""),
            ],
            "escape" =>
            [
                Query("raw", """{"type":"string","enum":["a\"b\\c{d}","e"]}"""),
                Query("phase", """{"type":"string","enum":["Open","Closed"]}"""),
                Node("page", "query", false, """{"type":"integer"}""", "at most 40"),
            ],
            "count" =>
            [
                Query("count", """{"type":"integer","minimum":2,"maximum":4}""", true),
                Query("most", """{"type":"integer","minimum":2,"maximum":4}"""),
                Query("ratio", """{"type":"number","minimum":0.5,"maximum":1.5}"""),
            ],
            _ =>
            [
                Query("big", """{"type":"integer","minimum":2,"maximum":4}"""),
                Query("part", """{"type":"number","minimum":0.5,"maximum":1.1}"""),
                Query("money", """{"type":"number","minimum":1,"maximum":9.070368868759527}"""),
            ],
        };

        using var document = JsonDocument.Parse(SecOpenApi.Document(Built.Value.Assembly));
        var parameters = document.RootElement.GetProperty("paths").GetProperty("/api/v1/pin/" + path)
            .GetProperty("get").GetProperty("parameters");

        Assert.Equal("[" + string.Join(",", nodes) + "]", parameters.GetRawText());
    }

    private static GeneratorCompileHarness.Outcome RouteToken(string type, string constraint)
    {
        var source = $$"""
            using System.Threading.Tasks;
            using Microsoft.AspNetCore.Http;
            using Neemle.ApiLite;
            namespace Token
            {
                public enum Phase { Open }

                [ApiController("things")]
                public sealed class C
                {
                    [Get("x/{id}")]
                    public Task<IResult> A([ApiParam("d", {{constraint}})] {{type}} id) => null!;
                }
            }
            """;
        return GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("RouteToken", source, GeneratorCompileHarness.PlatformReferences()),
            new ApiGenerator());
    }

    private static string[] Refusals(string type, string constraint) =>
        [.. RouteToken(type, constraint).Diagnostics.Where(d => d.Id == "APILITE012").Select(d => d.GetMessage())];

    [Theory(DisplayName = "[SEC][UC-026] a text constraint on a route token that is not a string is APILITE012: the "
                          + "check it would emit does not compile")]
    [InlineData("int", "MinLength = 1")]
    [InlineData("int?", "MinLength = 1")]
    [InlineData("long", "MinLength = 1")]
    [InlineData("bool", "MinLength = 1")]
    [InlineData("double", "MinLength = 1")]
    [InlineData("float", "MinLength = 1")]
    [InlineData("decimal", "MinLength = 1")]
    [InlineData("System.DateTime", "MinLength = 1")]
    [InlineData("System.DateOnly", "MinLength = 1")]
    [InlineData("int", "MaxLength = 3")]
    [InlineData("int", "Values = new[] { \"1\" }")]
    [InlineData("int", "ValuesFrom = typeof(Phase)")]
    [InlineData("System.DateOnly", "Format = \"date\"")]
    public void A_text_constraint_on_a_typed_route_token_is_refused(string type, string constraint) =>
        Assert.Contains("describe TEXT", Assert.Single(Refusals(type, constraint)), StringComparison.Ordinal);

    [Theory(DisplayName = "[UC-026] a string route token takes a text constraint")]
    [InlineData("string")]
    [InlineData("string?")]
    public void A_string_route_token_takes_a_text_constraint(string type)
    {
        var run = RouteToken(type, "MinLength = 1");

        EndpointRuntimeHarness.AssertNoErrors("generator", run.Diagnostics);
        EndpointRuntimeHarness.AssertNoErrors("compilation", run.Output.GetDiagnostics());
        Assert.DoesNotContain(run.Diagnostics, d => d.Id == "APILITE012");
    }

    [Theory(DisplayName = "[UC-026] the capacity of a route token follows the type it is read as")]
    [InlineData("string", "string", true)]
    [InlineData("int", "int", false)]
    [InlineData("dateonly", "System.DateOnly", false)]
    public void A_route_token_is_text_only_as_a_string(string query, string type, bool text) =>
        Assert.Equal(
            text ? ApiParamCapacity.Text.ToString() : ApiParamCapacity.None.ToString(),
            ApiParams.CapacityOf("route", query, type).ToString());
}
