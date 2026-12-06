using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.EndpointRuntimeHarness;

namespace Neemle.ApiLite.Tests;

// Rulebook 701.4, input abuse and injection on a body of ANY shape (JsonLiteValue, UC-019): the value is untrusted and
// is written back by the codec, never concatenated, so whatever it holds comes back as the same valid JSON; and a
// value nested past what a reader can bear is refused, not a crash.
[Trait("Layer", "Integration")]
public sealed class SecJsonLiteValueBodyTests
{
    private const string Route = "/api/v1/values/inspect";

    private static readonly string U = "\\" + "u";

    private const string Source = """
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.JsonLite;

        namespace SecValue;

        public sealed record Inspected(string Kind, JsonLiteValue Value);

        public static class Marker
        {
            public static int Calls;
        }

        [ApiController("values")]
        public sealed class ValuesController
        {
            [Post("inspect")]
            public Task<Outcome<Inspected>> Inspect(JsonLiteValue value)
            {
                Marker.Calls++;
                return Task.FromResult(Outcome<Inspected>.Ok(new Inspected(value.Kind.ToString(), value)));
            }
        }
        """;

    private static readonly Lazy<Assembly> Loaded = new(() =>
    {
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("SecValue", Source, GeneratorCompileHarness.PlatformReferences()),
            new ApiGenerator(), new JsonCodecGenerator());
        AssertNoErrors("generator", run.Diagnostics);
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        return assembly;
    });

    public static TheoryData<string> Hostile => new()
    {
        """{"a":"say \"hi\" \\ back","b":null}""",
        """["</script><img src=x>",1.50,-0,2.5e3,true]""",
        """{"__proto__":{"admin":true},"constructor":{"x":1}}""",
        """{"quote\"key":"\"},\"admin\":true,{\"x\":\""}""",
        "{\"k\":\"nul" + U + "0000 ls " + U + "2028 pair " + U + "d83d" + U + "de00\"}",
    };

    [Theory(DisplayName = "[SEC][UC-019] a value of any shape is written back as the JSON it was read as: hostile "
                          + "strings and key names cannot add a member or break out of the answer")]
    [MemberData(nameof(Hostile))]
    public async Task A_hostile_value_is_written_back_as_the_same_json(string body)
    {
        var response = await Post(Encoding.UTF8.GetBytes(body));

        Assert.Equal((200, 1), (response.Status, response.Ran));
        using var doc = JsonDocument.Parse(response.Text);
        Assert.Equal(["kind", "value"], doc.RootElement.EnumerateObject().Select(p => p.Name).ToArray());
        var written = doc.RootElement.GetProperty("value").GetRawText();
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(body), JsonNode.Parse(written)), written);
    }

    [Fact(DisplayName = "[SEC][UC-019] number text is kept exactly as written, so a value cannot be changed by the "
                        + "round trip (1.50 stays 1.50)")]
    public async Task Number_text_survives_the_round_trip()
    {
        var response = await Post(Encoding.UTF8.GetBytes("[1.50,2.5e3,-0]"));

        Assert.Contains("[1.50,2.5e3,-0]", response.Text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-019] a value nested 50000 deep is refused 400 and does not exhaust the stack")]
    public async Task A_nesting_bomb_is_refused_without_a_crash()
    {
        var response = await Post(Encoding.UTF8.GetBytes(new string('[', 50_000) + new string(']', 50_000)));

        Assert.Equal(400, response.Status);
        Assert.Equal(0, response.Ran);
        Assert.DoesNotContain("kind", response.Text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-019] a body that is not JSON is refused 400 and never reaches the action, and a JSON "
                        + "null is a value of kind Null, not a missing body")]
    public async Task Non_json_is_refused_and_null_is_a_value()
    {
        var nothing = await Post(Encoding.UTF8.GetBytes("null"));
        var garbage = await Post(Encoding.UTF8.GetBytes("{not json"));

        Assert.Equal((200, 1), (nothing.Status, nothing.Ran));
        Assert.Contains("\"kind\":\"Null\"", nothing.Text, StringComparison.Ordinal);
        Assert.Equal(400, garbage.Status);
        Assert.Equal(0, garbage.Ran);
        Assert.DoesNotContain("kind", garbage.Text, StringComparison.Ordinal);
    }

    private static Task<SecEndpoints.Response> Post(byte[] body)
    {
        var sp = BaseServices(null).BuildServiceProvider();
        return SecEndpoints.SendAsync(Loaded.Value, sp, "POST", Route, ctx =>
        {
            ctx.Request.ContentType = "application/json";
            ctx.Request.Body = new MemoryStream(body);
        });
    }
}
