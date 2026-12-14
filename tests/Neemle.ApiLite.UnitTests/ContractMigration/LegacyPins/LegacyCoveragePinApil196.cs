// TRANSITIONAL: APIL-199 deletes this directory
//
// APIL-196 (T6e1), LegacyCoveragePin convention (TL ruling 5e6955ee on APIL-198; TL rulings on APIL-196). APIL-196
// moved SecMcpGeneratedHostTests and McpBodyValidationTests off the Legacy form, which retired their Legacy behaviour
// checks while that path ships until APIL-199. The coverage gate stays green without these rows; they are here for
// behaviour. Each Pin_ row copies a row of origin/main f1defba (tests/Neemle.ApiLite.IntegrationTests), its
// assertions verbatim; the fixture is trimmed to three tools, with thing.create standing for the tenant-free thing.get.
//
//   Pin row                                              origin/main row it copies
//   Pin_a_tenant_bound_tool_is_default_deny              A_tenant_bound_tool_is_default_deny
//   Pin_an_admitted_tenant_bound_tool_runs               An_admitted_tenant_bound_tool_runs
//   Pin_a_host_refusal_is_answered_verbatim              A_host_refusal_is_answered_verbatim
//   Pin_the_host_is_asked_with_what_the_caller_sent      The_host_is_asked_with_what_the_caller_sent
//   Pin_admission_is_answered_before_the_body_is_validated   Admission_comes_before_validation (McpBodyValidationTests;
//                                                        its non-vacuity assertion added)
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.EndpointRuntimeHarness;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class LegacyCoveragePinApil196Tests
{
    private static readonly Guid Caller = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private const string Arguments = """{"id":"22222222-2222-2222-2222-222222222222"}""";

    private const string Source = """
        using System;
        using System.Collections.Generic;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace SecMcp;

        public sealed record Row(string Id, string Note);

        public sealed record Payload([property: Required] string Name);

        public static class Marker
        {
            public static int Calls;

            public static readonly List<string> Admissions = new();

            public static T Hit<T>(T value)
            {
                Calls++;
                return value;
            }
        }

        public static class RowView
        {
            public static string Render(Row row) => "row:" + row.Id + ":" + row.Note;
        }

        [ApiController("things")]
        public sealed class ThingsController
        {
            [McpTenancy(McpTenancyClass.Bound, ScopeArg = "scopeId")]
            [McpTool("thing.bound", Description = "bound", Mask = "Thing unavailable", View = typeof(RowView))]
            [Get("bound")]
            public Task<Outcome<Row>> Bound(string scopeId) =>
                Task.FromResult(Marker.Hit(Outcome<Row>.Ok(new Row(scopeId, "b"))));

            [McpTenancy(McpTenancyClass.Resolved, Kind = ResolvableKinds.Parcel, IdArg = "id")]
            [McpTool("thing.resolved", Description = "resolved", Mask = "Thing unavailable", View = typeof(RowView))]
            [Get("resolved/{id}")]
            public Task<Outcome<Row>> Resolved(Guid id) =>
                Task.FromResult(Marker.Hit(Outcome<Row>.Ok(new Row("r", "r"))));

            [McpTenancy(McpTenancyClass.TenantFree, Reason = "fixture")]
            [McpTool("thing.create", Description = "create", Mask = "Thing unavailable", View = typeof(RowView))]
            [Post("")]
            public Task<Outcome<Row>> Create(Payload body) =>
                Task.FromResult(Marker.Hit(Outcome<Row>.Ok(new Row(body.Name, "-"))));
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

            protected override Task<string?> AdmitTenancy(
                IServiceProvider services, string rpcId, Guid userId, McpTenancyClass scope,
                string? tenantArg, string? scopeArg, string? kind, string? idValue)
            {
                Marker.Admissions.Add(
                    scope + "|" + tenantArg + "|" + scopeArg + "|" + kind + "|" + idValue + "|" + userId);
                if (rpcId == "\"admit\"") return Task.FromResult<string?>(null);
                if (rpcId == "\"deny\"")
                    return Task.FromResult<string?>(McpWire.ToolError(rpcId, "ADMISSION-REFUSED"));
                return base.AdmitTenancy(services, rpcId, userId, scope, tenantArg, scopeArg, kind, idValue);
            }
        }
        """;

    private static readonly Lazy<Assembly> Built = new(() =>
    {
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("SecMcpPin", Source, GeneratorCompileHarness.PlatformReferences()),
            new ApiGenerator(), new McpToolGenerator(), new JsonCodecGenerator(), new ValidationGenerator());
        AssertNoErrors("generator", run.Diagnostics);
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        return assembly;
    });

    [Theory(DisplayName = "[APIL-196 pin] a Bound or Resolved tool is refused by the default AdmitTenancy, with the "
        + "documented text, and its action does not run")]
    [InlineData("thing.bound", """{"scopeId":"s"}""")]
    [InlineData("thing.resolved", Arguments)]
    public async Task Pin_a_tenant_bound_tool_is_default_deny(string tool, string arguments)
    {
        var answer = Answer(await Call(arguments, "1", tool));

        Assert.True(answer.IsError);
        Assert.Contains("admits no tenancy", answer.Text, StringComparison.Ordinal);
        Assert.Equal(0, SecProbe.Calls(Built.Value));
        Assert.DoesNotContain("row:", answer.Text, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "[APIL-196 pin] a Bound or Resolved tool the host's AdmitTenancy admits runs the action")]
    [InlineData("thing.bound", """{"scopeId":"s"}""", "row:s:b")]
    [InlineData("thing.resolved", Arguments, "row:r:r")]
    public async Task Pin_an_admitted_tenant_bound_tool_runs(string tool, string arguments, string expected)
    {
        var answer = Answer(await Call(arguments, "\"admit\"", tool));

        Assert.False(answer.IsError);
        Assert.Equal(expected, answer.Text);
        Assert.Equal(1, SecProbe.Calls(Built.Value));
    }

    [Theory(DisplayName = "[APIL-196 pin] a refusal the host's AdmitTenancy returns is answered verbatim and the action "
        + "does not run, for a tenant-free and a bound tool alike")]
    [InlineData("thing.create", """{"name":"n"}""")]
    [InlineData("thing.bound", """{"scopeId":"s"}""")]
    public async Task Pin_a_host_refusal_is_answered_verbatim(string tool, string arguments)
    {
        var answer = Answer(await Call(arguments, "\"deny\"", tool));

        Assert.True(answer.IsError);
        Assert.Equal("ADMISSION-REFUSED", answer.Text);
        Assert.Equal(0, SecProbe.Calls(Built.Value));
        Assert.DoesNotContain("row:", answer.Text, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "[APIL-196 pin] the wrapper hands AdmitTenancy the class, the scope argument, the kind, the id "
        + "value the caller sent and the caller's own id")]
    [InlineData("thing.bound", """{"scopeId":"s-1"}""", "Bound||s-1|||")]
    [InlineData("thing.resolved", Arguments,
        "Resolved|||" + ResolvableKinds.Parcel + "|22222222-2222-2222-2222-222222222222|")]
    public async Task Pin_the_host_is_asked_with_what_the_caller_sent(string tool, string arguments, string expected)
    {
        await Call(arguments, "1", tool);

        var asked = Assert.Single((List<string>)Built.Value.GetType("SecMcp.Marker")!
            .GetField("Admissions")!.GetValue(null)!);
        Assert.Equal(expected + Caller, asked);
    }

    [Fact(DisplayName = "[APIL-196 pin] an admission refusal is answered before the body is validated: the refusal "
        + "text, not the validation text")]
    public async Task Pin_admission_is_answered_before_the_body_is_validated()
    {
        const string invalid = """{"name":""}""";

        var refused = Answer(await Call(invalid, "\"deny\"", "thing.create"));
        var admitted = Answer(await Call(invalid, "1", "thing.create"));

        Assert.True(refused.IsError);
        Assert.Contains("ADMISSION-REFUSED", refused.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Name is required", refused.Text, StringComparison.Ordinal);
        Assert.Contains("Name is required", admitted.Text, StringComparison.Ordinal);
        Assert.Equal(0, SecProbe.Calls(Built.Value));
    }

    private static async Task<string> Call(string arguments, string rpcId = "1", string tool = "thing.resolved")
    {
        SecProbe.Reset(Built.Value);
        ((List<string>)Built.Value.GetType("SecMcp.Marker")!.GetField("Admissions")!.GetValue(null)!).Clear();
        var host = (McpHost)Activator.CreateInstance(Built.Value.GetType("SecMcp.SecMcpHost")!)!;
        var services = BaseServices(null).BuildServiceProvider();
        var request = "{\"jsonrpc\":\"2.0\",\"id\":" + rpcId + ",\"method\":\"tools/call\",\"params\":{\"name\":"
            + "\"" + tool + "\",\"arguments\":" + arguments + "}}";
        using var doc = JsonDocument.Parse(request);
        return await host.AnswerAsync(
            "tools/call", doc.RootElement, rpcId, new McpCaller(Caller.ToString()), services, new ApiLiteOptions());
    }

    private static (bool IsError, string Text) Answer(string wire)
    {
        using var doc = JsonDocument.Parse(wire);
        Assert.True(doc.RootElement.TryGetProperty("result", out var result), wire);
        var isError = result.TryGetProperty("isError", out var flag) && flag.GetBoolean();
        return (isError, result.GetProperty("content")[0].GetProperty("text").GetString()!);
    }
}
