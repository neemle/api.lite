using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Integration")]
public sealed class ValidationMessageHostileBodyTests
{
    private sealed record Kind(string Name, string Attribute, string Violating);

    private static readonly Kind[] Kinds =
    [
        new("Required", "Required(ErrorMessage = {0})", ""),
        new("Email", "Email(ErrorMessage = {0})", "nobody"),
        new("MinLength", "MinLength(5, ErrorMessage = {0})", "abc"),
        new("MaxLength", "MaxLength(3, ErrorMessage = {0})", "abcd"),
    ];

    private static readonly (string Name, string Text)[] Rows =
    [
        ("double quote", "say \"no\""),
        ("backslash", "a\\b"),
        ("trailing backslash", "ends with a backslash \\"),
        ("newline", "a\nb"),
        ("carriage return and newline", "a\r\nb"),
        ("tab", "a\tb"),
        ("unit separator", "a\u001Fb"),
        ("nul", "a\u0000b"),
        ("next line U+0085", "a\u0085b"),
        ("line separator U+2028", "a\u2028b"),
        ("paragraph separator U+2029", "a\u2029b"),
        ("json fragment", "\",\"x\":\""),
        ("ten thousand characters", string.Concat(Enumerable.Repeat("ab\"\\x\u00e9\u2028", 2000))[..10_000]),
        ("lone high surrogate U+D800", "a\uD800b"),
        ("lone high surrogate at the end", "ab\uD83D"),
        ("lone low surrogate", "a\uDC00b"),
        ("reversed surrogate pair", "a\uDE00\uD83Db"),
        ("non BMP character", "ok \uD83D\uDE00 done"),
        ("bidi override, byte order mark and U+FFFF", "a\u202Eb\uFEFFc\uFFFFd"),
        ("html", "<script>alert(\"x\")</script>"),
    ];

    private static readonly Dictionary<string, string> Texts =
        Rows.ToDictionary(r => r.Name, r => r.Text, StringComparer.Ordinal);

    private static string Literal(string text)
    {
        var builder = new StringBuilder(text.Length + 2).Append('"');
        foreach (var c in text)
        {
            if (c == '"') builder.Append("\\\"");
            else if (c == '\\') builder.Append("\\\\");
            else if (c is >= ' ' and <= '~') builder.Append(c);
            else builder.Append("\\u").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
        }

        return builder.Append('"').ToString();
    }

    private static string Replaced(string text)
    {
        var builder = new StringBuilder();
        for (var i = 0; i < text.Length; i++)
        {
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                builder.Append(text[i]).Append(text[i + 1]);
                i++;
            }
            else builder.Append(char.IsSurrogate(text[i]) ? '\uFFFD' : text[i]);
        }

        return builder.ToString();
    }

    private static string TypeName(int kind, int row) => $"K{kind}R{row}";

    private static string Types()
    {
        var types = new StringBuilder();
        for (var k = 0; k < Kinds.Length; k++)
            for (var r = 0; r < Rows.Length; r++)
                types.Append("public sealed record ").Append(TypeName(k, r)).Append("([property: ")
                    .Append(string.Format(CultureInfo.InvariantCulture, Kinds[k].Attribute, Literal(Rows[r].Text)))
                    .AppendLine("] string? V);");

        return types.ToString();
    }

    private static string RestSource()
    {
        var actions = new StringBuilder();
        for (var k = 0; k < Kinds.Length; k++)
            for (var r = 0; r < Rows.Length; r++)
                actions.AppendLine($"[Post(\"k{k}r{r}\")] public Task<Outcome<{TypeName(k, r)}>> B{k}x{r}({TypeName(k, r)} body) => Task.FromResult(Outcome<{TypeName(k, r)}>.Ok(body));");

        for (var r = 0; r < Rows.Length; r++)
        {
            var values = "Values = new[] { " + Literal(Rows[r].Text) + " }";
            actions.AppendLine($"[Get(\"q{r}\")] public Task<IResult> Q{r}([ApiParam(\"which\", {values})] string? v) => Task.FromResult(Results.Ok());");
            actions.AppendLine($"[Get(\"p{r}/{{id}}\")] public Task<IResult> P{r}([ApiParam(\"which\", {values})] string id) => Task.FromResult(Results.Ok());");
        }

        return $$"""
            using System;
            using System.Threading.Tasks;
            using Microsoft.AspNetCore.Http;
            using Neemle.ApiLite;
            using Neemle.ApiLite.Validation;

            namespace Probe;

            {{Types()}}
            [ApiController("hostile")]
            public sealed class HostileController
            {
            {{actions}}
            }
            """;
    }

    private static string McpSource()
    {
        var tools = new StringBuilder();
        for (var k = 0; k < Kinds.Length; k++)
            for (var r = 0; r < Rows.Length; r++)
                tools.AppendLine($$"""
                        [McpTenancy(McpTenancyClass.TenantFree, Reason = "fixture")]
                        [McpTool("h{{k}}x{{r}}.go", Description = "go", Mask = "Thing not found or access denied", View = typeof(ThingView), Serialized = typeof(ThingJson))]
                        public Task<Outcome<Thing>> M{{k}}x{{r}}({{TypeName(k, r)}} body) => Task.FromResult(Outcome<Thing>.Ok(new Thing { Seen = "ok" }));
                    """);

        return $$"""
            using System;
            using System.Threading.Tasks;
            using Neemle.ApiLite;
            using Neemle.ApiLite.Validation;

            namespace Probe
            {
            {{Types()}}
                public sealed class Thing
                {
                    public string Seen { get; set; } = "";
                }

                public static class ThingView
                {
                    public static string Render(Thing thing) => thing.Seen;
                }

                [System.Text.Json.Serialization.JsonSerializable(typeof(Thing))]
                public sealed class ThingJson { }

                public sealed class HostileTools
                {
            {{tools}}
                }

                [McpToolHost]
                public partial class FixtureHost
                {
                    public Task<string?> AdmitTenancy(IServiceProvider sp, string rpcId, Guid userId, McpTenancyClass scope,
                        string? tenantArg, string? scopeArg, string? kind, string? idValue) =>
                        Task.FromResult<string?>(null);

                    public FixtureHost() { }

                    public Task Audit(
                        Pat pat, Guid tenantId, Guid scopeId, string entityType, Guid entityId, string action) =>
                        Task.CompletedTask;

                    public Task<string>? Run(string name, IServiceProvider scope, Pat pat, string id, Guid userId,
                        System.Text.Json.JsonElement arguments) => GeneratedTool(name, scope, pat, id, userId, arguments);

                    private sealed record Arg(
                        string Name, string Type, bool Required, string? Hint = null, bool AcceptsBareString = false);

                    private static readonly (string Name, string Desc, Arg[] Args)[] Tools =
                    {
                        ("other.tool", "a tool this fixture does not generate", [new Arg("id", "string", true)]),
                    };
                }
            }
            """;
    }

    private static readonly Guid Caller = Guid.Parse("44444444-4444-4444-4444-444444444444");
    private static readonly Guid TokenId = Guid.Parse("55555555-5555-5555-5555-555555555555");

    private static readonly BuildProperties JsonLite = new(new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["build_property.ApiLiteJson"] = "jsonlite",
    });

    private static readonly int EndpointCount = (Kinds.Length + 2) * Rows.Length;

    private static readonly Lazy<Assembly> Rest = new(() =>
    {
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("HostileRest", RestSource(), GeneratorCompileHarness.PlatformReferences()),
            JsonLite, new ApiGenerator(), new ValidationGenerator(), new JsonCodecGenerator());
        EndpointRuntimeHarness.AssertNoErrors("generator", run.Diagnostics);
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        return assembly;
    });

    private static readonly Lazy<Type> Mcp = new(() =>
    {
        var compilation = GeneratorCompileHarness.Compile(
            "HostileMcp", McpSource(), GeneratorCompileHarness.ShippedReferences());
        var run = GeneratorCompileHarness.Run(compilation, new McpToolGenerator(), new ValidationGenerator());
        EndpointRuntimeHarness.AssertNoErrors("generator", run.Diagnostics);
        return GeneratorCompileHarness.EmitAndLoad(run).GetType("Probe.FixtureHost")!;
    });

    public static TheoryData<string, string> BodyCases()
    {
        var data = new TheoryData<string, string>();
        foreach (var kind in Kinds)
            foreach (var row in Rows)
                data.Add(kind.Name, row.Name);

        return data;
    }

    public static TheoryData<string> RowNames()
    {
        var data = new TheoryData<string>();
        foreach (var row in Rows) data.Add(row.Name);
        return data;
    }

    private static int KindIndex(string kind) => Array.FindIndex(Kinds, k => k.Name == kind);

    private static int RowIndex(string row) => Array.FindIndex(Rows, r => r.Name == row);

    private static Task<EndpointRuntimeHarness.Captured> Send(
        string route, IReadOnlyDictionary<string, string> routeValues, Action<HttpContext> prepare)
    {
        var sp = EndpointRuntimeHarness.BaseServices(null).BuildServiceProvider();
        var endpoint = EndpointRuntimeHarness.EndpointFor(Rest.Value, route, sp, EndpointCount);
        return EndpointRuntimeHarness.InvokeAsync(endpoint, sp, routeValues, prepare);
    }

    private static Task<EndpointRuntimeHarness.Captured> PostBody(string kind, string row, string json) =>
        Send($"/api/v1/hostile/k{KindIndex(kind)}r{RowIndex(row)}", new Dictionary<string, string>(), ctx =>
        {
            ctx.Request.Method = "POST";
            ctx.Request.ContentType = "application/json";
            ctx.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(json));
        });

    private static void AssertOneErrorMember(EndpointRuntimeHarness.Captured answer, string expected)
    {
        Assert.Equal(400, answer.StatusCode);
        Assert.Equal("application/json", answer.ContentType);
        using var document = JsonDocument.Parse(answer.Body);
        Assert.Equal(JsonValueKind.Object, document.RootElement.ValueKind);
        var member = Assert.Single(document.RootElement.EnumerateObject().ToArray());
        Assert.Equal("error", member.Name);
        Assert.Equal(JsonValueKind.String, member.Value.ValueKind);
        Assert.True(string.Equals(expected, member.Value.GetString(), StringComparison.Ordinal), "the error member is not the text");
    }

    private static string Call(string tool, string arguments)
    {
        using var doc = JsonDocument.Parse(arguments);
        var pat = new Pat { Id = TokenId, UserId = Caller, Name = "the calling token" };
        var host = Activator.CreateInstance(Mcp.Value)!;
        var run = Mcp.Value.GetMethod("Run", BindingFlags.Public | BindingFlags.Instance)!;
        var invoked = run.Invoke(host, [tool, null, pat, "1", Caller, doc.RootElement]);
        Assert.True(invoked is Task<string>, $"the generated dispatcher did not route '{tool}' to a wrapper");
        return ((Task<string>)invoked!).GetAwaiter().GetResult();
    }

    private static string ViolatingBody(string kind) =>
        JsonSerializer.Serialize(new Dictionary<string, string> { ["v"] = Kinds[KindIndex(kind)].Violating });

    [Theory(DisplayName = "[SEC][UC-024] a hostile ErrorMessage of each of the four kinds answers REST 400 application/json as one object whose only member error is the text")]
    [MemberData(nameof(BodyCases))]
    public async Task Rest_answers_one_json_object_with_the_text(string kind, string row)
    {
        var answer = await PostBody(kind, row, ViolatingBody(kind));

        AssertOneErrorMember(answer, Replaced(Texts[row]));
    }

    [Theory(DisplayName = "[SEC][UC-024] a hostile ErrorMessage of each of the four kinds answers an MCP tool error whose text is the text, with a parsing validation envelope")]
    [MemberData(nameof(BodyCases))]
    public void Mcp_answers_a_tool_error_with_the_text_and_a_validation_envelope(string kind, string row)
    {
        var expected = Replaced(Texts[row]);

        using var doc = JsonDocument.Parse(Call($"h{KindIndex(kind)}x{RowIndex(row)}.go", ViolatingBody(kind)));

        var result = doc.RootElement.GetProperty("result");
        Assert.True(result.GetProperty("isError").GetBoolean());
        var content = Assert.Single(result.GetProperty("content").EnumerateArray().ToArray());
        Assert.Equal("text", content.GetProperty("type").GetString());
        Assert.True(string.Equals(expected, content.GetProperty("text").GetString(), StringComparison.Ordinal), "the tool error text is not the text");
        var envelope = result.GetProperty("structuredContent");
        Assert.Equal(1, envelope.GetProperty("schemaVersion").GetInt32());
        Assert.Equal("tool_error", envelope.GetProperty("type").GetString());
        Assert.Equal("validation", envelope.GetProperty("kind").GetString());
        Assert.True(string.Equals(expected, envelope.GetProperty("message").GetString(), StringComparison.Ordinal), "the envelope message is not the text");
    }

    [Theory(DisplayName = "[SEC][UC-024] the Values of a constrained query parameter carry the hostile text into a REST 400 that is application/json and one object whose only member error is the refusal")]
    [MemberData(nameof(RowNames))]
    public async Task A_constrained_query_parameter_answers_one_json_object(string row)
    {
        var answer = await Send($"/api/v1/hostile/q{RowIndex(row)}", new Dictionary<string, string>(), ctx =>
        {
            ctx.Request.Method = "GET";
            ctx.Request.QueryString = new QueryString("?v=zzz");
        });

        AssertOneErrorMember(answer, "v must be one of: " + Replaced(Texts[row]));
    }

    [Theory(DisplayName = "[SEC][UC-024] the Values of a constrained route parameter carry the hostile text into a REST 400 that is application/json and one object whose only member error is the refusal")]
    [MemberData(nameof(RowNames))]
    public async Task A_constrained_route_parameter_answers_one_json_object(string row)
    {
        var answer = await Send($"/api/v1/hostile/p{RowIndex(row)}/{{id}}", new Dictionary<string, string> { ["id"] = "zzz" }, ctx =>
        {
            ctx.Request.Method = "GET";
        });

        AssertOneErrorMember(answer, "id must be one of: " + Replaced(Texts[row]));
    }

    [Theory(DisplayName = "[SEC][UC-024] a value inside the declared Values reaches the action over REST, so a refusal is the constraint and not the fixture")]
    [InlineData("q")]
    [InlineData("p")]
    public async Task A_listed_value_is_accepted(string shape)
    {
        var text = Texts["double quote"];
        var row = RowIndex("double quote");
        var answer = shape == "q"
            ? await Send($"/api/v1/hostile/q{row}", new Dictionary<string, string>(), ctx =>
            {
                ctx.Request.Method = "GET";
                ctx.Request.QueryString = new QueryString("?v=" + Uri.EscapeDataString(text));
            })
            : await Send($"/api/v1/hostile/p{row}/{{id}}", new Dictionary<string, string> { ["id"] = text }, ctx =>
            {
                ctx.Request.Method = "GET";
            });

        Assert.Equal(200, answer.StatusCode);
    }

    [Theory(DisplayName = "[SEC][UC-024] a body that breaks no rule reaches the action over REST and MCP whatever the hostile text says")]
    [InlineData("Required", "")]
    [InlineData("Email", "a@b")]
    [InlineData("MinLength", "abcde")]
    [InlineData("MaxLength", "ab")]
    public async Task A_valid_body_runs_the_action(string kind, string valid)
    {
        var json = JsonSerializer.Serialize(new Dictionary<string, string> { ["v"] = kind == "Required" ? "x" : valid });
        var row = "double quote";

        var answer = await PostBody(kind, row, json);

        Assert.Equal(200, answer.StatusCode);
        using var doc = JsonDocument.Parse(Call($"h{KindIndex(kind)}x{RowIndex(row)}.go", json));
        Assert.False(doc.RootElement.GetProperty("result").TryGetProperty("isError", out _));
    }
}
