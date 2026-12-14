using System.Reflection;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-9: a body shape a tool binds member by member is checked by the same generated validator the REST endpoint
// calls. An empty [Required] string, an empty Guid, a [MinLength] and an [Email] violation are refused with the tool
// error and the REST wording; a valid body runs the action; a body type with no rule gets no call at all; admission
// comes before validation, and two shapes of one action are each checked.
[Trait("Layer", "Unit")]
public sealed class McpBodyValidationTests
{
    private static readonly Guid Caller = Guid.Parse("44444444-4444-4444-4444-444444444444");
    private static readonly Guid TokenId = Guid.Parse("55555555-5555-5555-5555-555555555555");
    private const string SomeId = "11111111-1111-1111-1111-111111111111";
    private const string Good = $$"""{"name":"n","code":"abc","mail":"a@b.c","id":"{{SomeId}}"}""";

    [Theory(DisplayName = "a body that breaks a validation rule is refused with the tool error and the REST text, "
                          + "and the action does not run")]
    [InlineData("""{"name":"","code":"abc","mail":"a@b.c","id":"11111111-1111-1111-1111-111111111111"}""",
        "Name is required")]
    [InlineData("""{"name":"n","code":"abc","mail":"a@b.c","id":"00000000-0000-0000-0000-000000000000"}""",
        "Id is required")]
    [InlineData("""{"name":"n","code":"ab","mail":"a@b.c","id":"11111111-1111-1111-1111-111111111111"}""",
        "Code must be at least 3 characters")]
    [InlineData("""{"name":"n","code":"abc","mail":"nobody","id":"11111111-1111-1111-1111-111111111111"}""",
        "Mail must be a valid email")]
    public void A_rule_violation_is_refused(string arguments, string text)
    {
        var refused = Error("thing.create", arguments);

        Assert.Contains(text, refused, StringComparison.Ordinal);
        Assert.DoesNotContain("created=", refused, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a valid body reaches the action")]
    public void A_valid_body_runs_the_action()
    {
        Assert.Equal($"created=n/abc/a@b.c/{SomeId}", Ok("thing.create", Good));
    }

    [Fact(DisplayName = "a body with rules is validated in the wrapper after its admission and before the action; "
                        + "a body with no rule emits no call")]
    public void Only_a_body_with_a_validator_gets_the_call()
    {
        var generated = Generated.Value.Text;

        Assert.Contains(
            "GeneratedValidation.Validate(__body", Wrapper(generated, "ThingCreateTool"), StringComparison.Ordinal);
        Assert.DoesNotContain("GeneratedValidation", Wrapper(generated, "ThingPlainTool"), StringComparison.Ordinal);
        Assert.Equal("plain=x", Ok("thing.plain", """{"title":"x"}"""));
    }

    [Fact(DisplayName = "an admission refusal is answered before the body is validated: the refusal text, not the "
                        + "validation text")]
    public void Admission_comes_before_validation()
    {
        var invalid = Good.Replace("\"name\":\"n\"", "\"name\":\"\"");

        var refused = Call("thing.create", invalid, "deny");

        Assert.Contains("ADMISSION-REFUSED", refused, StringComparison.Ordinal);
        Assert.DoesNotContain("Name is required", refused, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an action with two body shapes validates each: the first and the second can refuse, and both "
                        + "valid run the action")]
    public void Two_shapes_are_each_checked()
    {
        var both = Good.TrimEnd('}') + ",\"label\":\"L\"}";
        var noLabel = both.Replace("\"L\"", "\"\"");
        var noName = both.Replace("\"name\":\"n\"", "\"name\":\"\"");

        Assert.Equal("two=n/L", Ok("thing.two", both));
        Assert.Contains("Label is required", Error("thing.two", noLabel), StringComparison.Ordinal);
        Assert.Contains("Name is required", Error("thing.two", noName), StringComparison.Ordinal);
        var generated = Wrapper(Generated.Value.Text, "ThingTwoTool");
        Assert.Contains("__body0", generated, StringComparison.Ordinal);
        Assert.Contains("__body1", generated, StringComparison.Ordinal);
    }

    private static string Ok(string tool, string arguments)
    {
        using var doc = JsonDocument.Parse(Call(tool, arguments));
        var result = doc.RootElement.GetProperty("result");
        Assert.False(result.TryGetProperty("isError", out _), $"expected an OK answer, got: {doc.RootElement}");
        return result.GetProperty("content")[0].GetProperty("text").GetString()!;
    }

    private static string Error(string tool, string arguments)
    {
        using var doc = JsonDocument.Parse(Call(tool, arguments));
        var result = doc.RootElement.GetProperty("result");
        Assert.True(
            result.TryGetProperty("isError", out var flag) && flag.GetBoolean(),
            $"expected a refusal, got: {doc.RootElement}");
        return result.GetProperty("content")[0].GetProperty("text").GetString()!;
    }

    private static string Call(string tool, string argumentsJson, string rpcId = "1")
    {
        using var doc = JsonDocument.Parse(argumentsJson);
        var pat = new Pat { Id = TokenId, UserId = Caller, Name = "the calling token" };
        var host = Activator.CreateInstance(Generated.Value.Host)!;
        var run = Generated.Value.Host.GetMethod("Run", BindingFlags.Public | BindingFlags.Instance)!;
        var http = new DefaultHttpContext();
        var body = new MemoryStream();
        http.Response.Body = body;
        var services = new ServiceCollection()
            .AddSingleton<IHttpContextAccessor>(new HttpContextAccessor { HttpContext = http });
        if (rpcId == "deny") services.AddSingleton<IAdmissionStage>(new RefusingStage("ADMISSION-REFUSED"));
        var invoked = run.Invoke(host, [tool, services.BuildServiceProvider(), pat, rpcId, Caller, doc.RootElement]);
        Assert.True(invoked is Task<string>, $"the generated dispatcher did not route '{tool}' to a wrapper");
        var answered = ((Task<string>)invoked!).GetAwaiter().GetResult();
        return answered.Length > 0 ? answered : Encoding.UTF8.GetString(body.ToArray());
    }

    private sealed class RefusingStage(string refusal) : IAdmissionStage
    {
        public async ValueTask<bool> AdmitAsync(HttpContext ctx)
        {
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
            await ctx.Response.WriteAsync(refusal);
            return false;
        }
    }

    private static string Wrapper(string generated, string method)
    {
        var start = generated.IndexOf($"Task<string> {method}(", StringComparison.Ordinal);
        Assert.True(start >= 0, $"{method} was not emitted at all:\n{generated}");
        var end = generated.IndexOf("Task<string> ", start + 1, StringComparison.Ordinal);
        return end < 0 ? generated[start..] : generated[start..end];
    }

    private static readonly Lazy<(Type Host, string Text)> Generated = new(Build, isThreadSafe: true);

    private static (Type Host, string Text) Build()
    {
        var compilation = GeneratorCompileHarness.Compile(
            "McpBodyValidation", Source,
            [
                .. GeneratorCompileHarness.ShippedReferences(),
                TestMetadataCache.FromFile(typeof(HttpContext).Assembly.Location),
                TestMetadataCache.FromFile(typeof(ServiceProviderServiceExtensions).Assembly.Location),
            ]);
        var (withOutput, diagnostics, _) = GeneratorCompileHarness.Run(
            compilation, new McpToolGenerator(), new ValidationGenerator());
        Assert.True(diagnostics.All(d => d.Severity != DiagnosticSeverity.Error),
            "the generators refused the fixture: "
            + string.Join(" | ", diagnostics.Select(d => d.Id + ":" + d.GetMessage())));
        using var image = new MemoryStream();
        var emitted = withOutput.Emit(image);
        Assert.True(emitted.Success, "the fixture and its generated code did not compile together: "
            + string.Join(" | ", emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)
                .Select(d => d.Id + ":" + d.GetMessage())));
        // The generated tool wrappers only: the validator class itself is another generated file.
        var text = string.Concat(withOutput.SyntaxTrees.Select(t => t.ToString())
            .Where(t => !t.Contains("static class GeneratedValidation", StringComparison.Ordinal)));
        return (Assembly.Load(image.ToArray()).GetType("FxBody.FixtureHost")!, text);
    }

    private const string Source = """
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace FxBody
        {
            public sealed record Payload(
                [property: Required] string Name,
                [property: MinLength(3)] string? Code,
                [property: Email] string? Mail,
                [property: Required] Guid Id);

            public sealed record Plain(string? Title);

            public sealed record Tagged([property: Required] string Label);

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

            public sealed class ThingController
            {
                [McpTool("thing.create", Description = "create a thing", Mask = "Thing not found or access denied",
                    View = typeof(ThingView), Serialized = typeof(ThingJson))]
                public Task<Outcome<Thing>> Create(Payload body) => Task.FromResult(Outcome<Thing>.Ok(
                    new Thing { Seen = $"created={body.Name}/{body.Code}/{body.Mail}/{body.Id}" }));

                [McpTool("thing.plain", Description = "a body with no rule", Mask = "Thing not found or access denied",
                    View = typeof(ThingView), Serialized = typeof(ThingJson))]
                public Task<Outcome<Thing>> PlainOne(Plain body) =>
                    Task.FromResult(Outcome<Thing>.Ok(new Thing { Seen = "plain=" + body.Title }));

                [McpTool("thing.two", Description = "two bodies", Mask = "Thing not found or access denied",
                    View = typeof(ThingView), Serialized = typeof(ThingJson))]
                public Task<Outcome<Thing>> Two(Payload first, Tagged second) =>
                    Task.FromResult(Outcome<Thing>.Ok(new Thing { Seen = $"two={first.Name}/{second.Label}" }));
            }

            [McpToolHost]
            public partial class FixtureHost
            {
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
