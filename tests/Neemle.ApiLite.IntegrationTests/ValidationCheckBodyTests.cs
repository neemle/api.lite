using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.EndpointRuntimeHarness;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Integration")]
public sealed class ValidationCheckBodyTests : IClassFixture<ValidationCheckBodyTests.Server>
{
    private const string Marker = "CHECK-MARKER-9d41e7b2c0";

    private const string Source = """
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace CheckProbe;

        public static class Marker
        {
            public static int Calls;
        }

        public static class Rules
        {
            public static int Calls;
            public static string? Message;
            public static bool Sane(string? v) { Calls++; return v != "invalid"; }
            public static string? Say(string? v) { Calls++; return v == "say" ? Message : null; }
            public static bool Explode(string? v)
            {
                Calls++;
                if (v == "explode")
                    throw new InvalidOperationException("CHECK-MARKER-9d41e7b2c0 from CheckProbe.Rules.Explode");
                return true;
            }
        }

        public sealed record Payload(
            [property: Check(typeof(Rules), nameof(Rules.Sane))] string? Name,
            [property: Check(typeof(Rules), nameof(Rules.Say))] string? Note,
            [property: Check(typeof(Rules), nameof(Rules.Explode))] string? Boom);

        public static class PayloadView
        {
            public static string Render(Payload payload) => "ok:" + payload.Name;
        }

        [ApiController("payloads")]
        public sealed class PayloadsController
        {
            [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
            [McpTool("payload.create", Description = "create", Mask = "Payload unavailable",
                View = typeof(PayloadView))]
            [Post("")]
            public Task<Outcome<Payload>> Create(Payload body)
            {
                Marker.Calls++;
                return Task.FromResult(Outcome<Payload>.Ok(body));
            }
        }

        [McpToolHost]
        public partial class CheckHost : McpHost
        {
        }
        """;

    public sealed class Server : IAsyncLifetime
    {
        private LoopbackMcpHost? host;

        internal Assembly Assembly { get; private set; } = null!;

        internal ApiLiteMcpHostRegistration Registration { get; private set; } = null!;

        internal IServiceProvider Services => host!.Services;

        internal HttpClient Client { get; private set; } = null!;

        public async Task InitializeAsync()
        {
            var name = "CheckProbe" + Guid.NewGuid().ToString("N");
            var references = GeneratorCompileHarness.PlatformReferencesWith(
                new[] { "Neemle.ApiLite.Runtime.dll", "Neemle.ApiLite.Tests.dll" }
                    .Select(file => Path.Combine(AppContext.BaseDirectory, file)));
            var run = GeneratorCompileHarness.Run(
                GeneratorCompileHarness.Compile(name, Source, references, uniqueName: false),
                new ApiGenerator(), new ValidationGenerator(), new JsonCodecGenerator(), new OpenApiGenerator(),
                new McpToolGenerator(), new RegistrationGenerator());
            AssertNoErrors("generator", run.Diagnostics);
            Assembly = GeneratorCompileHarness.EmitAndLoad(run);
            RuntimeHelpers.RunModuleConstructor(Assembly.ManifestModule.ModuleHandle);
            var module = ApiLiteRegistry.Modules.Single(m => m.Assembly == name);
            Registration = ApiLiteRegistry.McpHosts.Single(h => h.Assembly == name);

            host = await InProduction(() => LoopbackMcpHost.StartAsync(
                services => services.AddApiLite(),
                app => Isolated(module, Registration, () => app.MapApiLite())));
            Client = new HttpClient { BaseAddress = host.BaseAddress, Timeout = TimeSpan.FromSeconds(30) };
        }

        public async Task DisposeAsync()
        {
            Client?.Dispose();
            if (host is not null) await host.DisposeAsync();
        }

        private static async Task<LoopbackMcpHost> InProduction(Func<Task<LoopbackMcpHost>> start)
        {
            string[] names = ["ASPNETCORE_ENVIRONMENT", "DOTNET_ENVIRONMENT"];
            var previous = names.Select(Environment.GetEnvironmentVariable).ToArray();
            foreach (var name in names) Environment.SetEnvironmentVariable(name, Environments.Production);
            try
            {
                return await start();
            }
            finally
            {
                for (var i = 0; i < names.Length; i++) Environment.SetEnvironmentVariable(names[i], previous[i]);
            }
        }

        private static void Isolated(ApiLiteModule module, ApiLiteMcpHostRegistration host, Action action)
        {
            const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
            var registry = typeof(ApiLiteRegistry);
            var gate = (System.Threading.Lock)registry.GetField("Gate", flags)!.GetValue(null)!;
            var modules = (List<ApiLiteModule>)registry.GetField("modules", flags)!.GetValue(null)!;
            var hosts = (List<ApiLiteMcpHostRegistration>)registry.GetField("mcpHosts", flags)!.GetValue(null)!;
            lock (gate)
            {
                var savedModules = modules.ToArray();
                var savedHosts = hosts.ToArray();
                modules.Clear();
                hosts.Clear();
                modules.Add(module);
                hosts.Add(host);
                try { action(); }
                finally
                {
                    modules.Clear();
                    modules.AddRange(savedModules);
                    hosts.Clear();
                    hosts.AddRange(savedHosts);
                }
            }
        }
    }

    private readonly Server server;

    public ValidationCheckBodyTests(Server server)
    {
        this.server = server;
        Set("Marker", "Calls", 0);
        Set("Rules", "Calls", 0);
        Set("Rules", "Message", null);
    }

    private void Set(string type, string field, object? value) =>
        server.Assembly.GetType("CheckProbe." + type)!.GetField(field)!.SetValue(null, value);

    private int Count(string type, string field) =>
        (int)server.Assembly.GetType("CheckProbe." + type)!.GetField(field)!.GetValue(null)!;

    private sealed record Answer(int Status, string Body, string Headers, string? ContentType);

    private async Task<Answer> Send(string path, string json)
    {
        using var content = new StringContent(json, Encoding.UTF8, "application/json");
        using var response = await server.Client.PostAsync(path, content);
        var headers = string.Join("\n", response.Headers.Concat(response.Content.Headers)
            .Select(h => h.Key + ": " + string.Join(",", h.Value)));
        return new Answer(
            (int)response.StatusCode, await response.Content.ReadAsStringAsync(), headers,
            response.Content.Headers.ContentType?.MediaType);
    }

    private Task<Answer> Rest(string body) => Send("/api/v1/payloads", body);

    private Task<Answer> Mcp(string arguments, bool notification = false) => Send(
        "/mcp",
        (notification ? "{\"jsonrpc\":\"2.0\"," : "{\"jsonrpc\":\"2.0\",\"id\":7,")
        + "\"method\":\"tools/call\",\"params\":{\"name\":\"payload.create\",\"arguments\":" + arguments + "}}");

    private static (bool IsError, string Text) Tool(Answer answer)
    {
        Assert.Equal(200, answer.Status);
        using var document = JsonDocument.Parse(answer.Body);
        var result = document.RootElement.GetProperty("result");
        var isError = result.TryGetProperty("isError", out var flag) && flag.GetBoolean();
        return (isError, result.GetProperty("content")[0].GetProperty("text").GetString()!);
    }

    private static readonly IReadOnlyDictionary<string, string> Texts =
        new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["plain"] = "not today",
        ["quote and newline"] = "say \"no\"\nthen \\ stop",
        ["control"] = "a\tb\u0000c\u001Fd\u2028e",
        ["json fragment"] = "\",\"error\":\"x",
        ["emoji"] = "ok \uD83D\uDE00 done",
        ["empty"] = string.Empty,
        ["lone high"] = "a\uD800b",
        ["lone low at the end"] = "ab\uDC00",
        ["long"] = string.Concat(Enumerable.Repeat("ab\"\\\n\u0001x", 1700))[..10_000],
    };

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

    public static TheoryData<string> TextNames()
    {
        var data = new TheoryData<string>();
        foreach (var name in Texts.Keys) data.Add(name);
        return data;
    }

    [Fact(DisplayName = "[UC-025] the host is the production one, and a body that passes every check reaches the "
                        + "action once, each method called once")]
    public async Task A_valid_body_runs_the_action_once()
    {
        Assert.True(server.Services.GetRequiredService<IHostEnvironment>().IsProduction());

        var answer = await Rest("""{"name":"n","note":"fine","boom":"fine"}""");

        Assert.Equal(200, answer.Status);
        Assert.Equal(1, Count("Marker", "Calls"));
        Assert.Equal(3, Count("Rules", "Calls"));
    }

    [Fact(DisplayName = "[UC-025] a bool method that returns false is the 400 first-error answer with the default "
                        + "text, and the action does not run")]
    public async Task A_false_answer_is_a_400_with_the_default_text()
    {
        var answer = await Rest("""{"name":"invalid","note":"fine","boom":"fine"}""");

        Assert.Equal(
            (400, "application/json", """{"error":"Name is not valid"}"""),
            (answer.Status, answer.ContentType, answer.Body));
        Assert.Equal(0, Count("Marker", "Calls"));
        Assert.Equal(1, Count("Rules", "Calls"));
    }

    [Theory(DisplayName = "[SEC][UC-025] the text a string? method returns travels through the first-error "
                          + "escaping: one JSON object whose error member is the text, a quote, a newline or a "
                          + "control character included")]
    [MemberData(nameof(TextNames))]
    public async Task A_returned_text_is_escaped_over_REST(string name)
    {
        Set("Rules", "Message", Texts[name]);

        var answer = await Rest("""{"name":"n","note":"say","boom":"fine"}""");

        Assert.Equal((400, "application/json"), (answer.Status, answer.ContentType));
        using var document = JsonDocument.Parse(answer.Body);
        var member = Assert.Single(document.RootElement.EnumerateObject().ToArray());
        Assert.Equal("error", member.Name);
        Assert.Equal(Replaced(Texts[name]), member.Value.GetString());
        Assert.Equal((0, 2), (Count("Marker", "Calls"), Count("Rules", "Calls")));
    }

    [Theory(DisplayName = "[SEC][UC-025] the same text over the MCP tool is a tool error whose text is the returned "
                          + "text, in a valid JSON-RPC answer")]
    [MemberData(nameof(TextNames))]
    public async Task A_returned_text_is_escaped_over_MCP(string name)
    {
        Set("Rules", "Message", Texts[name]);

        var (isError, text) = Tool(await Mcp("""{"name":"n","note":"say","boom":"fine"}"""));

        Assert.True(isError);
        Assert.Equal(Replaced(Texts[name]), text);
        Assert.Equal((0, 2), (Count("Marker", "Calls"), Count("Rules", "Calls")));
    }

    [Fact(DisplayName = "[UC-025] over MCP a false answer is the tool error with the default text, a valid body "
                        + "runs the action, and each method is called once")]
    public async Task The_tool_follows_the_same_rules()
    {
        var refused = Tool(await Mcp("""{"name":"invalid","note":"fine","boom":"fine"}"""));
        Assert.Equal((true, "Name is not valid"), refused);
        Assert.Equal((0, 1), (Count("Marker", "Calls"), Count("Rules", "Calls")));

        Set("Rules", "Calls", 0);
        var accepted = Tool(await Mcp("""{"name":"n","note":"fine","boom":"fine"}"""));
        Assert.Equal((false, "ok:n"), accepted);
        Assert.Equal((1, 3), (Count("Marker", "Calls"), Count("Rules", "Calls")));
    }

    [Fact(DisplayName = "[SEC][UC-025] an exception of the method over REST is the host's own error answer: not a "
                        + "400, not the exception's text, and neither the marker nor a stack frame in the body or the "
                        + "headers")]
    public async Task An_exception_over_REST_is_the_hosts_error_answer()
    {
        var answer = await Rest("""{"name":"n","note":"fine","boom":"explode"}""");

        Assert.Equal(500, answer.Status);
        Assert.Equal("", answer.Body);
        AssertNothingOfTheException(answer);
        Assert.Equal(0, Count("Marker", "Calls"));
    }

    [Fact(DisplayName = "[SEC][UC-025] an exception of the method over the MCP tool leaves the wrapper and the host "
                        + "unanswered by the tool: the host's own 500, with neither the marker nor a stack frame in "
                        + "the body or the headers")]
    public async Task An_exception_over_MCP_is_the_hosts_error_answer()
    {
        var answer = await Mcp("""{"name":"n","note":"fine","boom":"explode"}""");

        Assert.Equal(500, answer.Status);
        Assert.Equal("", answer.Body);
        AssertNothingOfTheException(answer);
        Assert.Equal(0, Count("Marker", "Calls"));
    }

    [Fact(DisplayName = "[SEC][UC-025] the MCP host does not turn an exception of the method into a tool error: the "
                        + "call itself throws the method's exception")]
    public async Task The_host_does_not_catch_the_exception()
    {
        using var document = JsonDocument.Parse(
            """
            {"jsonrpc":"2.0","id":7,"method":"tools/call","params":{"name":"payload.create",
            "arguments":{"name":"n","boom":"explode"}}}
            """);
        var host = server.Registration.Create(server.Services);

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => host.AnswerAsync(
            "tools/call", document.RootElement, "7", new McpCaller(null), server.Services,
            server.Services.GetRequiredService<ApiLiteOptions>()));

        Assert.StartsWith(Marker, thrown.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-025] a tools/call sent as a notification is answered 202 with no body, by the "
                        + "host's framing, so nothing of the exception is answered either")]
    public async Task A_notification_answers_nothing_of_the_exception()
    {
        var answer = await Mcp("""{"name":"n","note":"fine","boom":"explode"}""", notification: true);

        Assert.Equal(202, answer.Status);
        Assert.Equal("", answer.Body);
        AssertNothingOfTheException(answer);
    }

    private static void AssertNothingOfTheException(Answer answer)
    {
        foreach (var text in new[] { answer.Body, answer.Headers })
        {
            Assert.DoesNotContain(Marker, text, StringComparison.Ordinal);
            Assert.DoesNotContain("Explode", text, StringComparison.Ordinal);
            Assert.DoesNotContain("CheckProbe", text, StringComparison.Ordinal);
            Assert.DoesNotContain("InvalidOperationException", text, StringComparison.Ordinal);
            Assert.DoesNotContain("   at ", text, StringComparison.Ordinal);
        }
    }
}
