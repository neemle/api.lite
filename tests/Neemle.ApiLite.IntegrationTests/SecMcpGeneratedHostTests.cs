using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.EndpointRuntimeHarness;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Integration")]
public sealed class SecMcpGeneratedHostTests
{
    private static readonly Guid Caller = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private const string Source = """
        using System;
        using System.Collections.Generic;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        [assembly: Neemle.ApiLite.Declarations.ApiLiteModel("scope", typeof(string), typeof(SecMcp.ScopeAccess),
            Reach = nameof(SecMcp.ScopeAccess.Reach))]
        [assembly: Neemle.ApiLite.Declarations.ApiLiteModel("parcel", typeof(System.Guid), typeof(SecMcp.ParcelAccess),
            Reach = nameof(SecMcp.ParcelAccess.Reach), Resolve = nameof(SecMcp.ParcelAccess.Resolve))]

        namespace SecMcp;

        public sealed record Row(string Id, string Note);

        public sealed record Payload([property: Required] string Name, [property: Email] string? Mail);

        public sealed record NewThing(
            string Name, [property: McpConfiguredMap] IReadOnlyDictionary<string, object?>? Fields = null);

        public static class Marker
        {
            public static int Calls;

            public static bool Admit;

            public static readonly List<string> Admissions = new();

            public static T Hit<T>(T value)
            {
                Calls++;
                return value;
            }
        }

        public sealed class ScopeAccess
        {
            public Task<bool> Reach(Guid caller, string id)
            {
                Marker.Admissions.Add("reach|" + id + "|" + caller);
                return Task.FromResult(Marker.Admit);
            }
        }

        public sealed class ParcelAccess
        {
            public Task<Guid?> Resolve(string kind, string idValue)
            {
                Marker.Admissions.Add("resolve|" + kind + "|" + idValue);
                return Task.FromResult<Guid?>(Guid.Parse(idValue));
            }

            public Task<bool> Reach(Guid caller, Guid id)
            {
                Marker.Admissions.Add("reach|" + id + "|" + caller);
                return Task.FromResult(Marker.Admit);
            }
        }

        public static class RowView
        {
            public static string Render(Row row) => "row:" + row.Id + ":" + row.Note;
        }

        [ApiController("things")]
        public sealed class ThingsController
        {
            [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
            [McpTool("thing.get", Description = "read", Mask = "Thing unavailable", View = typeof(RowView))]
            [Get("{id}")]
            public Task<Outcome<Row>> Get(string id) => Task.FromResult(Marker.Hit(id switch
            {
                "absent" => Outcome<Row>.NotFound("row absent: secret-a"),
                "denied" => Outcome<Row>.Forbidden("not yours: secret-b"),
                "invalid" => Outcome<Row>.Invalid("bad id format"),
                _ => Outcome<Row>.Ok(new Row(id, "n")),
            }));

            [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
            [McpTool("thing.own", Description = "own", Mask = "Thing unavailable", View = typeof(RowView))]
            [RequirePermission("things.own")]
            public Task<Outcome<Row>> Own(string id) =>
                Task.FromResult(Marker.Hit(Outcome<Row>.Ok(new Row(id, "o"))));

            [McpAccess(McpAccessClass.Bound, Model = "scope", Arg = "scopeId")]
            [McpTool("thing.bound", Description = "bound", Mask = "Thing unavailable", View = typeof(RowView))]
            [Authorize]
            [Get("bound")]
            public Task<Outcome<Row>> Bound(string scopeId) =>
                Task.FromResult(Marker.Hit(Outcome<Row>.Ok(new Row(scopeId, "b"))));

            [McpAccess(McpAccessClass.Resolved, Model = "parcel", Kind = ResolvableKinds.Parcel, IdArg = "id")]
            [McpTool("thing.resolved", Description = "resolved", Mask = "Thing unavailable", View = typeof(RowView))]
            [Authorize]
            [Get("resolved/{id}")]
            public Task<Outcome<Row>> Resolved(Guid id) =>
                Task.FromResult(Marker.Hit(Outcome<Row>.Ok(new Row("r", "r"))));

            [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
            [McpTool("thing.create", Description = "create", Mask = "Thing unavailable", View = typeof(RowView))]
            [Post("")]
            public Task<Outcome<Row>> Create(Payload body) =>
                Task.FromResult(Marker.Hit(Outcome<Row>.Ok(new Row(body.Name, body.Mail ?? "-"))));

            [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
            [McpTool("thing.fields", Description = "fields", Mask = "Thing unavailable", View = typeof(RowView))]
            [Post("fields")]
            public Task<Outcome<Row>> Fields(NewThing body) =>
                Task.FromResult(Marker.Hit(Outcome<Row>.Ok(new Row(body.Name, (body.Fields?.Count ?? 0).ToString()))));
        }

        [McpToolHost]
        public partial class SecMcpHost : McpHost
        {
            protected override IReadOnlyList<McpToolSpec> Catalogue => GeneratedCatalogue();

            protected override IReadOnlyDictionary<string, string> OutputSchemas => GeneratedOutputSchemas();

            protected override Task<string>? Dispatch(
                string name, IServiceProvider services, McpCaller caller, string id, Guid userId,
                System.Text.Json.JsonElement arguments) =>
                GeneratedTool(name, services, caller, id, userId, arguments);
        }
        """;

    private static readonly Lazy<Assembly> Built = new(() =>
    {
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("SecMcp", Source, GeneratorCompileHarness.PlatformReferences()),
            new ApiGenerator(), new McpToolGenerator(), new JsonCodecGenerator(), new ValidationGenerator());
        AssertNoErrors("generator", run.Diagnostics);
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        return assembly;
    });

    public static TheoryData<string> Polluted => new()
    {
        """{"id":"a","id":"b"}""",
        """{"id":"a","isAdmin":true}""",
        """{"id":"a","__proto__":{"id":"b"}}""",
        """{}""",
        """{"id":["a"]}""",
        """{"id":{"x":1}}""",
    };

    [Theory(DisplayName = "[SEC][UC-009] a duplicated, unknown, missing or wrong-kind argument is refused with a tool "
                          + "error by the generated catalogue and the action does not run")]
    [MemberData(nameof(Polluted))]
    public async Task A_polluted_argument_set_never_reaches_the_action(string arguments)
    {
        var answer = Answer(await Call("thing.get", arguments));

        Assert.True(answer.IsError);
        Assert.Equal(0, SecProbe.Calls(Built.Value));
        Assert.DoesNotContain("row:", answer.Text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-009] a well-formed call to a tenant-free tool runs, so the refusals above are the "
                        + "argument checks")]
    public async Task A_well_formed_tenant_free_call_runs()
    {
        var answer = Answer(await Call("thing.get", """{"id":"ok"}"""));

        Assert.False(answer.IsError);
        Assert.Equal("row:ok:n", answer.Text);
        Assert.Equal(1, SecProbe.Calls(Built.Value));
        Assert.Equal(["stage"], Admissions());
    }

    [Theory(DisplayName = "[SEC][UC-010] a Bound or Resolved tool whose model gate does not admit the caller is "
                          + "refused Forbidden, and a host that registered no access service for the model gets no "
                          + "answer: the action runs in neither")]
    [InlineData("thing.bound", """{"scopeId":"s"}""", "SecMcp.ScopeAccess")]
    [InlineData("thing.resolved", """{"id":"22222222-2222-2222-2222-222222222222"}""", "SecMcp.ParcelAccess")]
    public async Task A_tenant_bound_tool_is_default_deny(string tool, string arguments, string service)
    {
        var answer = Answer(await Call(tool, arguments));

        Assert.True(answer.IsError);
        Assert.Equal("Forbidden", answer.Text);
        Assert.Equal(0, SecProbe.Calls(Built.Value));
        Assert.DoesNotContain("row:", answer.Text, StringComparison.Ordinal);

        var unwired = await Assert.ThrowsAsync<InvalidOperationException>(
            () => Call(tool, arguments, "\"admit\"", wired: false));
        Assert.Contains(service, unwired.Message, StringComparison.Ordinal);
        Assert.Equal(0, SecProbe.Calls(Built.Value));
    }

    [Theory(DisplayName = "[SEC][UC-010] a Bound or Resolved tool the host's model gate admits runs the action, so "
                          + "the default-deny above is the host's decision and not a tool that cannot run")]
    [InlineData("thing.bound", """{"scopeId":"s"}""", "row:s:b")]
    [InlineData("thing.resolved", """{"id":"22222222-2222-2222-2222-222222222222"}""", "row:r:r")]
    public async Task An_admitted_tenant_bound_tool_runs(string tool, string arguments, string expected)
    {
        var answer = Answer(await Call(tool, arguments, "\"admit\""));

        Assert.False(answer.IsError);
        Assert.Equal(expected, answer.Text);
        Assert.Equal(1, SecProbe.Calls(Built.Value));
    }

    [Theory(DisplayName = "[SEC][UC-010] a refusal the host's admission stage writes is answered verbatim and the "
                          + "action does not run, for a tenant-free and a bound tool alike")]
    [InlineData("thing.get", """{"id":"ok"}""")]
    [InlineData("thing.bound", """{"scopeId":"s"}""")]
    public async Task A_host_refusal_is_answered_verbatim(string tool, string arguments)
    {
        var answer = Answer(await Call(tool, arguments, "\"deny\""));

        Assert.True(answer.IsError);
        Assert.Equal("HOST-REFUSED", answer.Text);
        Assert.Equal(0, SecProbe.Calls(Built.Value));
        Assert.DoesNotContain("row:", answer.Text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-009] an absent row and a denied caller are ONE answer, byte for byte, and neither "
                        + "carries the action's own text: the Mask is all a caller learns")]
    public async Task Absence_and_denial_are_indistinguishable()
    {
        var absent = await Call("thing.get", """{"id":"absent"}""");
        var denied = await Call("thing.get", """{"id":"denied"}""");

        Assert.Equal(1, SecProbe.Calls(Built.Value));
        Assert.Equal(absent, denied);
        var answer = Answer(absent);
        Assert.True(answer.IsError);
        Assert.Equal("Thing unavailable", answer.Text);
        Assert.DoesNotContain("secret", absent, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-009] a refusal that is neither absence nor denial keeps its own text, so the Mask "
                        + "hides only what must be hidden")]
    public async Task A_validation_refusal_keeps_its_text()
    {
        var answer = Answer(await Call("thing.get", """{"id":"invalid"}"""));

        Assert.True(answer.IsError);
        Assert.Equal("bad id format", answer.Text);
    }

    [Theory(DisplayName = "[SEC][UC-013] a configured-map value that is an array or an object, or a repeated key, is "
                          + "refused before the action runs")]
    [InlineData("""{"name":"n","fields":{"color":["red"]}}""", "Non-scalar map value")]
    [InlineData("""{"name":"n","fields":{"color":{"deep":1}}}""", "Non-scalar map value")]
    [InlineData("""{"name":"n","fields":{"a":1,"a":2}}""", "Repeated map key")]
    [InlineData("""{"name":"n","fields":[1]}""", "object")]
    public async Task A_non_scalar_or_repeated_map_value_is_refused(string arguments, string expected)
    {
        var answer = Answer(await Call("thing.fields", arguments));

        Assert.True(answer.IsError);
        Assert.Contains(expected, answer.Text, StringComparison.Ordinal);
        Assert.Equal(0, SecProbe.Calls(Built.Value));
        Assert.DoesNotContain("row:", answer.Text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-013] scalar map values (string, number, boolean, null) reach the action")]
    public async Task Scalar_map_values_are_admitted()
    {
        var answer = Answer(await Call(
            "thing.fields", """{"name":"n","fields":{"color":"red","w":1.5,"b":true,"z":null}}"""));

        Assert.Equal("row:n:4", answer.Text);
        Assert.Equal(1, SecProbe.Calls(Built.Value));
    }

    [Theory(DisplayName = "[SEC][UC-022] a body shape that breaks a validation rule is refused with the validator's "
                          + "text before the action runs")]
    [InlineData("""{"name":""}""", "Name is required")]
    [InlineData("""{"name":"   "}""", "Name is required")]
    [InlineData("""{"name":"n","mail":"nobody"}""", "Mail must be a valid email")]
    public async Task A_body_shape_rule_violation_is_refused_before_the_action(string arguments, string expected)
    {
        var answer = Answer(await Call("thing.create", arguments));

        Assert.True(answer.IsError);
        Assert.Contains(expected, answer.Text, StringComparison.Ordinal);
        Assert.Equal(0, SecProbe.Calls(Built.Value));
        Assert.DoesNotContain("row:", answer.Text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-022] a valid body shape reaches the action, so the refusals above are the rules")]
    public async Task A_valid_body_shape_runs()
    {
        var answer = Answer(await Call("thing.create", """{"name":"n","mail":"a@b.c"}"""));

        Assert.Equal("row:n:a@b.c", answer.Text);
        Assert.Equal(1, SecProbe.Calls(Built.Value));
    }

    private static List<string> Admissions() =>
        (List<string>)Built.Value.GetType("SecMcp.Marker")!.GetField("Admissions")!.GetValue(null)!;

    [Theory(DisplayName = "[SEC][UC-010] the generated wrapper hands the host's declared questions exactly the "
                          + "permission, the scope argument, the kind and the id value the caller sent and the "
                          + "caller's own id, in order, so the host decides on what was asked")]
    [InlineData("thing.own", """{"id":"ok"}""", "stage;permission|{caller}|things.own")]
    [InlineData("thing.bound", """{"scopeId":"s-1"}""", "reach|s-1|{caller};stage")]
    [InlineData("thing.resolved", """{"id":"22222222-2222-2222-2222-222222222222"}""",
        "resolve|" + ResolvableKinds.Parcel + "|22222222-2222-2222-2222-222222222222;"
        + "reach|22222222-2222-2222-2222-222222222222|{caller};stage")]
    public async Task The_host_is_asked_with_what_the_caller_sent(string tool, string arguments, string expected)
    {
        await Call(tool, arguments, "\"admit\"");

        Assert.Equal(
            expected.Replace("{caller}", Caller.ToString(), StringComparison.Ordinal),
            string.Join(";", Admissions()));
    }

    [Fact(DisplayName = "[SEC][UC-010] the host generated from the shared Mcp fixture asks its declared model gate "
                        + "about the caller and the id, and refuses, before the action")]
    public void The_shared_fixture_host_emits_its_model_gate()
    {
        var source = File.ReadAllText(LibraryTree.Path(
                "tests", "Neemle.ApiLite.TestSupport", "ApiLiteBindings", "Mcp.fixture"))
            .Replace("{REQUIRED}", "", StringComparison.Ordinal);

        var (diagnostics, generated) = GeneratorCompileHarness.Generate(
            GeneratorCompileHarness.Compile(
                "Bnd", source, GeneratorCompileHarness.ShippedReferences(), uniqueName: false),
            "ApiLite.McpTools.g.cs", new McpToolGenerator());

        Assert.DoesNotContain(diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        var flat = GeneratedText.Compact(generated);
        var resolved = flat.IndexOf(
            GeneratedText.Compact("GetRequiredService<global::Bnd2.ThingAccess>"), StringComparison.Ordinal);
        var asked = flat.IndexOf(
            GeneratedText.Compact("if (!await __acc0_0.Reach(__uid, __m0.Value))"), StringComparison.Ordinal);
        var action = flat.IndexOf(GeneratedText.Compact(".Update("), StringComparison.Ordinal);
        Assert.True(resolved >= 0, "the model's access service is not resolved:\n" + generated);
        Assert.True(asked > resolved, "the model gate is not asked and refused on:\n" + generated);
        Assert.True(action > asked, "the action is not behind the model gate:\n" + generated);
    }

    private static async Task<string> Call(string tool, string arguments, string rpcId = "1", bool wired = true)
    {
        SecProbe.Reset(Built.Value);
        Admissions().Clear();
        Built.Value.GetType("SecMcp.Marker")!.GetField("Admit")!.SetValue(null, rpcId is "\"admit\"" or "\"deny\"");
        var host = (McpHost)Activator.CreateInstance(Built.Value.GetType("SecMcp.SecMcpHost")!)!;
        var http = new DefaultHttpContext();
        var body = new MemoryStream();
        http.Response.Body = body;
        var refusal = rpcId == "\"deny\"" ? McpWire.ToolError(rpcId, "HOST-REFUSED") : null;
        var registered = BaseServices(null)
            .AddSingleton<IHttpContextAccessor>(new HttpContextAccessor { HttpContext = http })
            .AddSingleton<IAuthorizer>(new Grants(Admissions()))
            .AddSingleton<IAdmissionStage>(new Stage(Admissions(), refusal));
        if (wired)
            foreach (var access in new[] { "SecMcp.ScopeAccess", "SecMcp.ParcelAccess" })
                registered.AddSingleton(Built.Value.GetType(access)!);
        var request = "{\"jsonrpc\":\"2.0\",\"id\":" + rpcId + ",\"method\":\"tools/call\",\"params\":{\"name\":\""
            + tool + "\",\"arguments\":" + arguments + "}}";
        using var doc = JsonDocument.Parse(request);
        var answered = await host.AnswerAsync(
            "tools/call", doc.RootElement, rpcId, new McpCaller(Caller.ToString()), registered.BuildServiceProvider(),
            new ApiLiteOptions());
        return answered.Length > 0 ? answered : Encoding.UTF8.GetString(body.ToArray());
    }

    private sealed class Grants(List<string> asked) : IAuthorizer
    {
        public Task<bool> HasPermissionAsync(string userId, string permission)
        {
            asked.Add("permission|" + userId + "|" + permission);
            return Task.FromResult(true);
        }
    }

    private sealed class Stage(List<string> asked, string? refusal) : IAdmissionStage
    {
        public async ValueTask<bool> AdmitAsync(HttpContext ctx)
        {
            asked.Add("stage");
            if (refusal is null) return true;
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
            await ctx.Response.WriteAsync(refusal);
            return false;
        }
    }

    private static (bool IsError, string Text) Answer(string wire)
    {
        using var doc = JsonDocument.Parse(wire);
        Assert.True(doc.RootElement.TryGetProperty("result", out var result), wire);
        var isError = result.TryGetProperty("isError", out var flag) && flag.GetBoolean();
        return (isError, result.GetProperty("content")[0].GetProperty("text").GetString()!);
    }
}
