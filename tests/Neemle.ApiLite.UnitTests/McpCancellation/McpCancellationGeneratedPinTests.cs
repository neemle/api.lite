using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.EndpointRuntimeHarness;

namespace Neemle.ApiLite.Tests;

// APIL-89 AC5 (scope): this leaf gives the request token to the host's Dispatch and to runtime-registry handlers only.
// A GENERATED [McpTool] action is not given it: the generated override still targets the six-parameter Dispatch and the
// generator reads no CancellationToken parameter. The generator half is B4g, APIL-170: when it lands it rewrites these
// two rows (the first one becomes a tool that receives the token) and no other leaf does.
[Trait("Layer", "Unit")]
public sealed class McpCancellationGeneratedPinTests
{
    private const string Header = """
        using System;
        using System.Collections.Generic;
        using System.Threading;
        using System.Threading.Tasks;
        using Neemle.ApiLite;

        namespace Pin;

        public sealed record Row(string Id);

        public static class Marker
        {
            public static int Calls;
        }

        public static class RowView
        {
            public static string Render(Row row) => "row:" + row.Id;
        }

        [McpToolHost]
        public partial class PinHost : McpHost
        {
            protected override IReadOnlyList<McpToolSpec> Catalogue => GeneratedCatalogue();

            protected override IReadOnlyDictionary<string, string> OutputSchemas => GeneratedOutputSchemas();

            protected override Task<string>? Dispatch(
                string name, IServiceProvider services, McpCaller caller, string id, Guid userId,
                System.Text.Json.JsonElement arguments) =>
                GeneratedTool(name, services, caller, id, userId, arguments);
        }

        """;

    private const string Plain = Header + """
        [ApiController("things")]
        public sealed class ThingsController
        {
            [McpTenancy(McpTenancyClass.TenantFree, Reason = "fixture")]
            [McpTool("thing.get", Description = "read", Mask = "Thing unavailable", View = typeof(RowView))]
            [Get("{id}")]
            public Task<Outcome<Row>> Get(string id)
            {
                Marker.Calls++;
                return Task.FromResult(Outcome<Row>.Ok(new Row(id)));
            }
        }
        """;

    private const string WithToken = Header + """
        [ApiController("things")]
        public sealed class ThingsController
        {
            [McpTenancy(McpTenancyClass.TenantFree, Reason = "fixture")]
            [McpTool("thing.get", Description = "read", Mask = "Thing unavailable", View = typeof(RowView))]
            [Get("{id}")]
            public Task<Outcome<Row>> Get(string id, CancellationToken cancellationToken) =>
                Task.FromResult(Outcome<Row>.Ok(new Row(id)));
        }
        """;

    private static GeneratorCompileHarness.Outcome Generate(string source) =>
        GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("Pin", source, GeneratorCompileHarness.PlatformReferences()),
            new ApiGenerator(), new McpToolGenerator(), new JsonCodecGenerator(), new ValidationGenerator());

    [Fact(DisplayName = "[APIL-89] a generated [McpTool] action with a CancellationToken parameter is not given the "
                        + "request token: the build refuses it (APIL-170 teaches the generator the parameter)")]
    public void A_generated_action_with_a_token_parameter_is_refused_until_APIL_170()
    {
        var errors = Generate(WithToken).Diagnostics
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .OrderBy(d => d.Id, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(["APILITE007", "JSONLITE001"], errors.Select(d => d.Id));
        Assert.Contains("System.Threading.CancellationToken", errors[1].GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[APIL-89] a generated host still runs through its old Dispatch override, and the generated "
                        + "code names no cancellation token")]
    public async Task A_generated_host_runs_through_the_old_override()
    {
        var run = Generate(Plain);
        AssertNoErrors("generator", run.Diagnostics);
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        var host = (McpHost)Activator.CreateInstance(assembly.GetType("Pin.PinHost")!)!;
        using var document = JsonDocument.Parse(
            """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"thing.get","arguments":{"id":"x"}}}""");

        var answer = await host.AnswerAsync(
            "tools/call", document.RootElement, "1", new McpCaller(null),
            BaseServices(null).BuildServiceProvider(), new ApiLiteOptions());

        Assert.Contains("row:x", answer, StringComparison.Ordinal);
        Assert.Equal(1, SecProbe.Calls(assembly));
        var generated = string.Concat(run.Output.SyntaxTrees.Select(t => t.ToString()));
        Assert.DoesNotContain("CancellationToken", generated, StringComparison.Ordinal);
        Assert.DoesNotContain("RequestAborted", generated, StringComparison.Ordinal);
    }
}
