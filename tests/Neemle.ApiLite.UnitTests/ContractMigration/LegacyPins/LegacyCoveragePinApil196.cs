// TRANSITIONAL: APIL-199 deletes this directory
//
// APIL-196 (T6e1), LegacyCoveragePin convention (TL ruling 5e6955ee on APIL-198; TL ruling on APIL-196 after QA
// b995bc68). APIL-196 moved SecMcpGeneratedHostTests to the declared form, which retired the only behaviour checks
// of two Legacy paths that ship until APIL-199. The coverage gate stays green without these rows; they are here for
// behaviour. Each Pin_ row is the thing.resolved row of a theory of origin/main f1defba
// tests/Neemle.ApiLite.IntegrationTests/SecMcpGeneratedHostTests.cs, its assertions verbatim; the fixture is trimmed
// to the Resolved tool.
//
//   src spot                                                       Pin row (origin/main row it copies)
//   Neemle.ApiLite.Runtime/McpHost.cs:43-47, a Resolved tool       Pin_a_resolved_tool_is_default_deny
//                                                                  (A_tenant_bound_tool_is_default_deny)
//   the same tool, admitted (the control of the row above)         Pin_an_admitted_resolved_tool_runs
//                                                                  (An_admitted_tenant_bound_tool_runs)
//   Neemle.ApiLite.Generator/McpToolGenerator.cs:1373-1379,        Pin_the_host_is_asked_with_the_resolved_kind_and_id
//   the kind and id value handed to AdmitTenancy                   (The_host_is_asked_with_what_the_caller_sent)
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

        namespace SecMcp;

        public sealed record Row(string Id, string Note);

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
            [McpTenancy(McpTenancyClass.Resolved, Kind = ResolvableKinds.Parcel, IdArg = "id")]
            [McpTool("thing.resolved", Description = "resolved", Mask = "Thing unavailable", View = typeof(RowView))]
            [Get("resolved/{id}")]
            public Task<Outcome<Row>> Resolved(Guid id) =>
                Task.FromResult(Marker.Hit(Outcome<Row>.Ok(new Row("r", "r"))));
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

    [Fact(DisplayName = "[APIL-196 pin] a Resolved tool is refused by the default AdmitTenancy, with the documented "
        + "text, and its action does not run")]
    public async Task Pin_a_resolved_tool_is_default_deny()
    {
        var answer = Answer(await Call(Arguments));

        Assert.True(answer.IsError);
        Assert.Contains("admits no tenancy", answer.Text, StringComparison.Ordinal);
        Assert.Equal(0, SecProbe.Calls(Built.Value));
        Assert.DoesNotContain("row:", answer.Text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[APIL-196 pin] a Resolved tool the host's AdmitTenancy admits runs the action")]
    public async Task Pin_an_admitted_resolved_tool_runs()
    {
        var answer = Answer(await Call(Arguments, "\"admit\""));

        Assert.False(answer.IsError);
        Assert.Equal("row:r:r", answer.Text);
        Assert.Equal(1, SecProbe.Calls(Built.Value));
    }

    [Fact(DisplayName = "[APIL-196 pin] the Resolved wrapper hands AdmitTenancy the class, the kind, the id value the "
        + "caller sent and the caller's own id")]
    public async Task Pin_the_host_is_asked_with_the_resolved_kind_and_id()
    {
        await Call(Arguments);

        var asked = Assert.Single((List<string>)Built.Value.GetType("SecMcp.Marker")!
            .GetField("Admissions")!.GetValue(null)!);
        Assert.Equal(
            "Resolved|||" + ResolvableKinds.Parcel + "|22222222-2222-2222-2222-222222222222|" + Caller, asked);
    }

    private static async Task<string> Call(string arguments, string rpcId = "1")
    {
        SecProbe.Reset(Built.Value);
        ((List<string>)Built.Value.GetType("SecMcp.Marker")!.GetField("Admissions")!.GetValue(null)!).Clear();
        var host = (McpHost)Activator.CreateInstance(Built.Value.GetType("SecMcp.SecMcpHost")!)!;
        var services = BaseServices(null).BuildServiceProvider();
        var request = "{\"jsonrpc\":\"2.0\",\"id\":" + rpcId + ",\"method\":\"tools/call\",\"params\":{\"name\":"
            + "\"thing.resolved\",\"arguments\":" + arguments + "}}";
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
