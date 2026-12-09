using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.EndpointRuntimeHarness;

namespace Neemle.ApiLite.Tests;

// APIL-170 (B4g): generated hosts compiled through the real generators against the real runtime, the way the
// cancellation rows of APIL-89 compile theirs. A fixture is a host declaration plus the tools of one controller.
internal static class GeneratedCancellationFixtures
{
    internal const string Header = """
        using System;
        using System.Collections.Generic;
        using System.Text.Json;
        using System.Threading;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Tests;

        namespace Pin;

        public sealed record Row(string Id);

        public static class RowView
        {
            public static string Render(Row row) => "row:" + row.Id;
        }

        """;

    // A host with nothing hand-written: the generator supplies its Dispatch.
    internal const string PlainHost = """
        [McpToolHost]
        public partial class PinHost : McpHost
        {
        }

        """;

    // The host of a build that predates the token: it overrides the six-parameter Dispatch and reaches the generated
    // tools through the six-argument GeneratedTool.
    internal const string SixParameterHost = """
        [McpToolHost]
        public partial class PinHost : McpHost
        {
            protected override Task<string>? Dispatch(
                string name, IServiceProvider services, McpCaller caller, string id, Guid userId, JsonElement arguments)
            {
                CancellationProbe.SixParameterCalls++;
                return GeneratedTool(name, services, caller, id, userId, arguments);
            }
        }

        """;

    // A host that takes the token itself: it overrides the seven-parameter Dispatch.
    internal const string SevenParameterHost = """
        [McpToolHost]
        public partial class PinHost : McpHost
        {
            protected override Task<string>? Dispatch(
                string name, IServiceProvider services, McpCaller caller, string id, Guid userId, JsonElement arguments,
                CancellationToken cancellationToken)
            {
                CancellationProbe.SevenParameterCalls++;
                return GeneratedToolWithToken(name, services, caller, id, userId, arguments, cancellationToken);
            }
        }

        """;

    // A host with a method NAMED Dispatch whose parameters are not the library's: an unrelated overload.
    internal const string UnrelatedOverloadHost = """
        [McpToolHost]
        public partial class PinHost : McpHost
        {
            private Task<string>? Dispatch(string name) => null;
        }

        """;

    // The tools: one that waits for its token, one that takes an argument and the token, one with the token first, and
    // one that never heard of a token.
    internal const string Tools = """
        [ApiController("things")]
        public sealed class ThingsController
        {
            [McpTool("thing.wait", Description = "waits", Mask = "Thing unavailable", View = typeof(RowView))]
            public async Task<Outcome<Row>> Wait(CancellationToken cancellationToken)
            {
                CancellationProbe.ActionCalls++;
                CancellationProbe.Seen = cancellationToken;
                CancellationProbe.CancelledOnEntry = cancellationToken.IsCancellationRequested;
                CancellationProbe.Entered.TrySetResult();
                try
                {
                    await Task.Delay(Timeout.Infinite, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    CancellationProbe.Observed.TrySetResult();
                }

                return Outcome<Row>.Ok(new Row("waited"));
            }

            [McpTool("thing.get", Description = "read", Mask = "Thing unavailable", View = typeof(RowView))]
            public Task<Outcome<Row>> Get(string id, CancellationToken cancellationToken)
            {
                CancellationProbe.ActionCalls++;
                CancellationProbe.Seen = cancellationToken;
                return Task.FromResult(Outcome<Row>.Ok(new Row(id)));
            }

            [McpTool("thing.lead", Description = "read", Mask = "Thing unavailable", View = typeof(RowView))]
            public Task<Outcome<Row>> Lead(CancellationToken cancellationToken, string id)
            {
                CancellationProbe.ActionCalls++;
                CancellationProbe.Seen = cancellationToken;
                return Task.FromResult(Outcome<Row>.Ok(new Row(id)));
            }

            [McpTool("thing.plain", Description = "read", Mask = "Thing unavailable", View = typeof(RowView))]
            public Task<Outcome<Row>> Plain(string id)
            {
                CancellationProbe.ActionCalls++;
                return Task.FromResult(Outcome<Row>.Ok(new Row(id)));
            }
        }
        """;

    // The same tools as they were written before the token: what tools/list must publish unchanged.
    internal const string ToolsWithoutToken = """
        [ApiController("things")]
        public sealed class ThingsController
        {
            [McpTool("thing.wait", Description = "waits", Mask = "Thing unavailable", View = typeof(RowView))]
            public Task<Outcome<Row>> Wait() => Task.FromResult(Outcome<Row>.Ok(new Row("waited")));

            [McpTool("thing.get", Description = "read", Mask = "Thing unavailable", View = typeof(RowView))]
            public Task<Outcome<Row>> Get(string id) => Task.FromResult(Outcome<Row>.Ok(new Row(id)));

            [McpTool("thing.lead", Description = "read", Mask = "Thing unavailable", View = typeof(RowView))]
            public Task<Outcome<Row>> Lead(string id) => Task.FromResult(Outcome<Row>.Ok(new Row(id)));

            [McpTool("thing.plain", Description = "read", Mask = "Thing unavailable", View = typeof(RowView))]
            public Task<Outcome<Row>> Plain(string id) => Task.FromResult(Outcome<Row>.Ok(new Row(id)));
        }
        """;

    internal sealed record Built(GeneratorCompileHarness.Outcome Run, Assembly? Assembly);

    internal static string Fixture(string host, string tools = Tools) => Header + host + "\n" + tools;

    internal static GeneratorCompileHarness.Outcome Generate(string source) =>
        GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile(
                "Pin" + Guid.NewGuid().ToString("N"), source,
                GeneratorCompileHarness.PlatformReferencesWith(
                    new[] { "Neemle.ApiLite.Runtime.dll", "Neemle.ApiLite.UnitTests.dll" }
                        .Select(f => Path.Combine(AppContext.BaseDirectory, f))),
                uniqueName: false),
            new ApiGenerator(), new McpToolGenerator(), new JsonCodecGenerator(), new ValidationGenerator(),
            new OpenApiGenerator(), new RegistrationGenerator());

    // Generates, requires that nothing was refused, emits and loads the fixture.
    internal static Built Build(string source)
    {
        var run = Generate(source);
        Assert.All(run.Result.Results, r => Assert.Null(r.Exception));
        Assert.Empty(run.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        return new Built(run, assembly);
    }

    internal static McpHost HostOf(Built built) =>
        (McpHost)Activator.CreateInstance(built.Assembly!.GetType("Pin.PinHost")!)!;

    internal static string Compact(string text) => System.Text.RegularExpressions.Regex.Replace(text, @"\s+", "");

    internal static string GeneratedText(Built built) =>
        string.Concat(built.Run.Output.SyntaxTrees.Select(t => t.ToString()));

    internal static IServiceProvider ServicesOf(CancellationToken aborted) =>
        BaseServices(null)
            .AddSingleton<IHttpContextAccessor>(
                new HttpContextAccessor { HttpContext = new DefaultHttpContext { RequestAborted = aborted } })
            .BuildServiceProvider();

    internal static async Task<string> CallAsync(McpHost host, string tool, string arguments, IServiceProvider services)
    {
        using var document = JsonDocument.Parse(
            $$$"""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"{{{tool}}}","arguments":{{{arguments}}}}}""");
        return await host.AnswerAsync(
            "tools/call", document.RootElement, "1", new McpCaller(null), services, new ApiLiteOptions());
    }

    internal static async Task<string> ListAsync(McpHost host)
    {
        using var document = JsonDocument.Parse("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}""");
        return await host.AnswerAsync(
            "tools/list", document.RootElement, "1", new McpCaller(null),
            BaseServices(null).BuildServiceProvider(), new ApiLiteOptions());
    }

    // The request is started on a connection the test cuts, on the real loopback host of APIL-172: the tool "thing.wait"
    // of the fixture awaits its token, and the test ends when the action has observed the cancellation. The ten seconds
    // of the rig only detect a failure; no duration is asserted.
    internal static async Task AbortedWaitIsObservedAsync(McpHost host)
    {
        await using var rig = await CancellationRig.StartAsync(host);
        using var detector = new CancellationTokenSource(CancellationRig.Detector);
        using var request = rig.Start("thing.wait");

        await CancellationProbe.Entered.Task.WaitAsync(detector.Token);
        Assert.False(CancellationProbe.CancelledOnEntry);
        Assert.False(CancellationProbe.Observed.Task.IsCompleted);
        await request.AbortAsync();
        await CancellationProbe.Observed.Task.WaitAsync(detector.Token);

        await Assert.ThrowsAnyAsync<HttpRequestException>(() => request.Response);
    }

    internal static string Text(string answer)
    {
        using var document = JsonDocument.Parse(answer);
        return document.RootElement.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString()!;
    }
}
