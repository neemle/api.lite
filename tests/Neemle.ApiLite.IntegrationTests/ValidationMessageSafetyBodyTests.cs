using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Integration")]
public sealed class ValidationMessageSafetyBodyTests
{
    private const string DefaultFixture = """
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace Probe;

        public sealed record Item([property: Required] Guid Id, [property: MinLength(3)] string? Code);

        [ApiController("items")]
        public sealed class ItemsController
        {
            [Post("one")]
            public Task<Outcome<Item>> Create(Item body) => Task.FromResult(Outcome<Item>.Ok(body));
        }
        """;

    private const string HostileFixture = """
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace Neemle.ApiLite.Validation
        {
            internal static class GeneratedValidation
            {
                public static string? Validate(Probe.Hostile d) => Probe.Source.Message;
            }
        }

        namespace Probe
        {
            public static class Source
            {
                public static string? Message { get; set; }
            }

            public sealed record Hostile([property: Required] string? Name);

            [ApiController("hostile")]
            public sealed class HostileController
            {
                [Post("one")]
                public Task<Outcome<Hostile>> Create(Hostile body) => Task.FromResult(Outcome<Hostile>.Ok(body));
            }
        }
        """;

    private static readonly IReadOnlyDictionary<string, string> Messages = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["plain"] = "Name is required",
        ["quote"] = "say \"no\"",
        ["backslash"] = "a\\b",
        ["newline"] = "a\nb",
        ["carriage return"] = "a\rb",
        ["tab"] = "a\tb",
        ["nul"] = "a\u0000b",
        ["unit separator"] = "a\u001Fb",
        ["line separator"] = "a\u2028b",
        ["json fragment"] = "\",\"x\":\"",
        ["emoji"] = "ok \uD83D\uDE00 done",
        ["empty"] = string.Empty,
        ["lone high"] = "a\uD800b",
        ["lone high at the end"] = "ab\uD83D",
        ["lone low"] = "a\uDC00b",
        ["ten thousand characters"] = string.Concat(Enumerable.Repeat("ab\"\\\n\u0001x", 1700))[..10_000],
    };

    private static readonly BuildProperties JsonLite = new(new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["build_property.ApiLiteJson"] = "jsonlite",
    });

    private static Assembly Build(string name, string source, params Microsoft.CodeAnalysis.IIncrementalGenerator[] generators)
    {
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile(name, source, GeneratorCompileHarness.PlatformReferences()), JsonLite, generators);
        EndpointRuntimeHarness.AssertNoErrors("generator", run.Diagnostics);
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        return assembly;
    }

    private static readonly Lazy<Assembly> Default = new(() =>
        Build("MessageSafetyDefault", DefaultFixture, new ApiGenerator(), new ValidationGenerator(), new JsonCodecGenerator()));

    private static readonly Lazy<Assembly> Hostile = new(() =>
        Build("MessageSafetyHostile", HostileFixture, new ApiGenerator(), new JsonCodecGenerator()));

    public static TheoryData<string> MessageNames()
    {
        var data = new TheoryData<string>();
        foreach (var name in Messages.Keys) data.Add(name);
        return data;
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

    private static async Task<EndpointRuntimeHarness.Captured> Post(Assembly assembly, string route, string json)
    {
        var sp = EndpointRuntimeHarness.BaseServices(null).BuildServiceProvider();
        var endpoint = EndpointRuntimeHarness.EndpointFor(assembly, route, sp, 1);
        return await EndpointRuntimeHarness.InvokeAsync(endpoint, sp, new Dictionary<string, string>(), ctx =>
        {
            ctx.Request.Method = "POST";
            ctx.Request.ContentType = "application/json";
            ctx.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(json));
        });
    }

    private static void Speak(string? message) =>
        Hostile.Value.GetType("Probe.Source")!.GetProperty("Message")!.SetValue(null, message);

    [Fact(DisplayName = "[SEC][UC-024] the first-error response of a default message is 400 application/json with the unchanged bytes")]
    public async Task A_default_message_answers_application_json()
    {
        var answer = await Post(Default.Value, "/api/v1/items/one", """{"id":"00000000-0000-0000-0000-000000000000","code":"abc"}""");

        Assert.Equal(400, answer.StatusCode);
        Assert.Equal("application/json", answer.ContentType);
        Assert.Equal("""{"error":"Id is required"}""", answer.Text);
    }

    [Fact(DisplayName = "[SEC][UC-024] a message of a second rule answers application/json too")]
    public async Task A_second_default_message_answers_application_json()
    {
        var answer = await Post(Default.Value, "/api/v1/items/one", """{"id":"0b4f8c55-2d1c-4c7a-9a35-6f2f9d2a7e11","code":"ab"}""");

        Assert.Equal(400, answer.StatusCode);
        Assert.Equal("application/json", answer.ContentType);
        Assert.Equal("""{"error":"Code must be at least 3 characters"}""", answer.Text);
    }

    [Theory(DisplayName = "[SEC][UC-024] the first-error response of a message with a quote, a control character or a surrogate is application/json and one object whose error member is the message")]
    [MemberData(nameof(MessageNames))]
    public async Task A_hostile_message_answers_one_json_object(string name)
    {
        var message = Messages[name];
        Speak(message);
        try
        {
            var answer = await Post(Hostile.Value, "/api/v1/hostile/one", """{"name":"x"}""");

            Assert.Equal(400, answer.StatusCode);
            Assert.Equal("application/json", answer.ContentType);
            using var document = JsonDocument.Parse(answer.Body);
            var member = Assert.Single(document.RootElement.EnumerateObject().ToArray());
            Assert.Equal("error", member.Name);
            Assert.Equal(Replaced(message), member.Value.GetString());
        }
        finally
        {
            Speak(null);
        }
    }

    [Fact(DisplayName = "[SEC][UC-024] a validator that finds nothing lets the body through, so the escaper is reached only with a message")]
    public async Task No_message_means_no_refusal()
    {
        Speak(null);

        var answer = await Post(Hostile.Value, "/api/v1/hostile/one", """{"name":"x"}""");

        Assert.Equal(200, answer.StatusCode);
    }
}
