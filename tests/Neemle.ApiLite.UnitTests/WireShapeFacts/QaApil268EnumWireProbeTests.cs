using System.Reflection;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Xunit;
using Xunit.Abstractions;

namespace Neemle.ApiLite.Tests;

// QA APIL-268, throwaway: EnumMember.JsonName beside what a REST endpoint built from the same source writes for the
// value and reads by name. Fails where a written name differs from the fact.
public sealed class QaApil268EnumWireProbeTests(ITestOutputHelper output)
{
    private const string Head = """
        #nullable enable
        using System;
        using System.Text.Json.Serialization;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.JsonLite;

        namespace Qa {

        """;

    private const string Members = """
        {
            NotStarted = 0,
            [JsonStringEnumMemberName("in-progress")] InProgress = 1,
            [JsonStringEnumMemberName("stj"), JsonLiteName("lite")] Both = 2,
            [JsonLiteName("lite-first"), JsonStringEnumMemberName("stj-second")] Reversed = 3,
            [JsonStringEnumMemberName("never-written")] Running = 1,
            PlainFirst = 4,
            [JsonStringEnumMemberName("second-alias")] SecondAlias = 4,
            [JsonStringEnumMemberName("first-renamed")] DeclaredFirst = 6,
            Later = 6,
            Z = 5,
            PascalValue = 7,
        }
        """;

    [Theory]
    [InlineData("converter")]
    [InlineData("global-camel")]
    public async Task Probe_json_names_beside_the_codec(string style)
    {
        var converter = style == "converter";
        await Probe(
            style, (converter ? "[JsonConverter(typeof(JsonStringEnumConverter<State>))]\n" : "")
            + "public enum State " + Members,
            converter
                ? BuildProperties.None
                : new BuildProperties(new Dictionary<string, string>
                {
                    ["build_property.JsonLiteEnumStyle"] = "String",
                    ["build_property.JsonLiteNaming"] = "CamelCase",
                }));
    }

    [Fact]
    public async Task Probe_json_names_of_a_flags_enum()
    {
        await Probe(
            "flags", """
            [Flags, JsonConverter(typeof(JsonStringEnumConverter<State>))]
            public enum State { None = 0, [JsonStringEnumMemberName("r")] Read = 1, Write = 2 }
            """, BuildProperties.None, 3);
    }

    private async Task Probe(string label, string declaration, BuildProperties properties, params int[] further)
    {
        var source = Head + declaration + "\npublic sealed record Job(State State);\n"
            + "[ApiController(\"qa\")] public sealed class Echoes { [Post(\"echo\")] public Task<Outcome<Job>> "
            + "Echo(Job body) => Task.FromResult(Outcome<Job>.Ok(body)); }\n}";
        var compilation = GeneratorCompileHarness.Compile(
            "Qe" + Guid.NewGuid().ToString("N"), source, GeneratedFixture.HostReferences(), uniqueName: false);
        var controller = compilation.GetTypeByMetadataName("Qa.Echoes")!;
        var (method, operation) = OperationReader.Read(controller, ModelDeclarations.Read(compilation)).Single();
        var options = properties.GlobalOptions;
        var shape = WireShape.Of(
            method, operation, compilation, OpenApiWireSettings.From(options), ApiLiteBindings.From(options));
        var run = GeneratorCompileHarness.Run(compilation, properties, new ApiGenerator(), new JsonCodecGenerator());
        EndpointRuntimeHarness.AssertNoErrors("generator", run.Diagnostics);
        Assembly assembly = GeneratedFixture.Load(run);

        var members = Assert.Single(shape.Enums).Members.ToArray();
        var wrong = new List<string>();
        foreach (var value in members.Select(m => (int)m.Value).Concat(further).Distinct())
        {
            var (status, text) = await Send(assembly, "{\"state\":" + value + "}");
            var told = members.Where(m => (int)m.Value == value).Select(m => m.Name + "->" + m.JsonName).ToArray();
            output.WriteLine($"{label}: value {value}: facts [{string.Join(", ", told)}] | REST {status} {text}");
            if (status != 200 || told.Length == 0) continue;
            using var echo = JsonDocument.Parse(text);
            var written = echo.RootElement.GetProperty("state").ToString();
            wrong.AddRange(members.Where(m => (int)m.Value == value && m.JsonName != written)
                .Select(m => $"{m.Name}: fact {m.JsonName}, written {written}"));
        }

        foreach (var name in members.SelectMany(m => new[] { m.Name, m.JsonName }).Distinct())
        {
            var (status, text) = await Send(assembly, "{\"state\":\"" + name + "\"}");
            output.WriteLine($"{label}: read \"{name}\" -> {status} {text}");
        }

        Assert.Empty(wrong);
    }

    private static async Task<(int Status, string Text)> Send(Assembly assembly, string body)
    {
        var sp = EndpointRuntimeHarness.BaseServices(null).BuildServiceProvider();
        var endpoint = EndpointRuntimeHarness.EndpointFor(assembly, "/api/v1/qa/echo", sp, 1);
        var answer = await EndpointRuntimeHarness.InvokeAsync(
            endpoint, sp, new Dictionary<string, string>(), ctx =>
            {
                ctx.Request.Method = "POST";
                ctx.Request.ContentType = "application/json";
                ctx.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body));
            });
        return (answer.StatusCode, answer.Text);
    }
}
