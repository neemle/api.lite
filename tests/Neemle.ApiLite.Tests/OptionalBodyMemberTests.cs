using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Neemle.JsonLite;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class OptionalBodyMemberTests
{
    private const string Fixture = """
        using System.Threading.Tasks;
        using Neemle.ApiLite;

        namespace Optioned
        {
            public sealed record Probe(string? Name, Optional<string> Code = default);

            public sealed record Seen(bool Present, string? Value, string? Name);

            [ApiController("probes")]
            public sealed class ProbesController
            {
                [Post("")]
                public Task<Outcome<Seen>> Echo(Probe body) =>
                    Task.FromResult(Outcome<Seen>.Ok(new Seen(body.Code.IsPresent, body.Code.Value, body.Name)));
            }
        }
        """;

    private static readonly Lazy<Assembly> Built = new(() =>
    {
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("Optioned", Fixture, GeneratorCompileHarness.PlatformReferences()),
            new ApiGenerator(), new JsonCodecGenerator());
        EndpointRuntimeHarness.AssertNoErrors("optional", run.Diagnostics);
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        return assembly;
    });

    private static async Task<EndpointRuntimeHarness.Captured> Post(string body)
    {
        var sp = EndpointRuntimeHarness.BaseServices(null).BuildServiceProvider();
        var endpoint = EndpointRuntimeHarness.EndpointFor(Built.Value, "/api/v1/probes", sp, 1);
        return await EndpointRuntimeHarness.InvokeAsync(endpoint, sp, new Dictionary<string, string>(), ctx =>
        {
            ctx.Request.Method = "POST";
            ctx.Request.ContentType = "application/json";
            ctx.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body));
        });
    }

    [Theory(DisplayName = "an Optional<T> body member tells an absent member from a null one and from a value")]
    [InlineData("""{"name":"n"}""", """{"present":false,"value":null,"name":"n"}""")]
    [InlineData("""{"code":null}""", """{"present":true,"value":null,"name":null}""")]
    [InlineData("""{"code":""}""", """{"present":true,"value":"","name":null}""")]
    [InlineData("""{"code":"USD"}""", """{"present":true,"value":"USD","name":null}""")]
    public async Task Absent_null_and_value_are_three_readings(string body, string seen)
    {
        var answer = await Post(body);

        Assert.Equal(200, answer.StatusCode);
        Assert.Equal(seen, answer.Text);
    }

    [Theory(DisplayName = "a value an Optional<string> does not admit is a malformed body: 400 invalid JSON body")]
    [InlineData("""{"code":1}""")]
    [InlineData("""{"code":true}""")]
    [InlineData("""{"code":["USD"]}""")]
    [InlineData("""{"code":{}}""")]
    public async Task A_wrong_token_is_refused(string body)
    {
        var answer = await Post(body);

        Assert.Equal(400, answer.StatusCode);
        Assert.Equal("""{"error":"invalid JSON body"}""", answer.Text);
    }

    [Fact(DisplayName = "an Optional<T> is written as its value, or null when it holds none")]
    public void Optional_is_written_as_its_value()
    {
        static string Write(Optional<string> value)
        {
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream))
                JsonLiteAdapters.WriteOptional(writer, value, (w, v) => w.WriteStringValue(v));
            return Encoding.UTF8.GetString(stream.ToArray());
        }

        Assert.Equal("\"USD\"", Write(Optional<string>.Of("USD")));
        Assert.Equal("null", Write(Optional<string>.Of(null)));
        Assert.Equal("null", Write(Optional<string>.Absent));
        Assert.False(Optional<string>.Absent.IsPresent);
    }
}
