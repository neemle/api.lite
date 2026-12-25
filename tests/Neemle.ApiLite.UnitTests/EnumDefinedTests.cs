using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Neemle.JsonLite;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-115: a number in a request body that its enum does not define is a 400 on both JSON paths.
[Trait("Layer", "Unit")]
public sealed class EnumDefinedTests
{
    public enum Colour { Negative = -1, Red = 1, Green = 2 }

    [Flags]
    public enum Grant { Read = 1, Write = 2 }

    [Flags]
    public enum Option { None = 0, Fast = 1, Safe = 4 }

    public enum Huge : ulong { Top = ulong.MaxValue }

    private sealed class Held<T> : JsonConverter<T>
    {
        public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            default!;

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
            writer.WriteNullValue();
    }

    public sealed record Shape(
        Colour One, Colour? Maybe, List<Colour> Many, Dictionary<Colour, Colour> Keyed, Huge Big,
        Optional<Colour> Bare, Optional<Colour?> Wrapped, Clearable<Colour> Cleared, StrictNumeric<Colour> Strict,
        List<int> Numbers,
        [property: JsonConverter(typeof(JsonStringEnumConverter))] Colour Text,
        [property: JsonConverter(typeof(Held<Colour>))] Colour Own,
        Dictionary<Huge, int> Vast);

    private static readonly JsonTypeInfo Body = new JsonSerializerOptions(JsonSerializerDefaults.Web)
    {
        TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
        Converters =
        {
            new Held<Optional<Colour?>>(), new Held<Clearable<Colour>>(), new Held<StrictNumeric<Colour>>(),
        },
    }.GetTypeInfo(typeof(Shape));

    private static Task Check(string body, JsonTypeInfo type)
    {
        var request = new DefaultHttpContext().Request;
        request.ContentType = "application/json";
        request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body));
        return ContextJsonBody.CheckAsync(request, type);
    }

    [Theory(DisplayName = "[UC-025] a number its enum defines, a name and a token of another kind are left to the "
                          + "reader")]
    [InlineData("""{"one":1}""")]
    [InlineData("""{"one":-1}""")]
    [InlineData("""{"one":"2"}""")]
    [InlineData("""{"one":"Red"}""")]
    [InlineData("""{"one":true}""")]
    [InlineData("""{"maybe":null}""")]
    [InlineData("""{"many":[1,2]}""")]
    [InlineData("""{"keyed":{"1":2,"Red":1}}""")]
    [InlineData("""{"big":18446744073709551615}""")]
    [InlineData("""{"bare":{"value":1}}""")]
    [InlineData("""{"wrapped":2,"cleared":1,"strict":-1}""")]
    [InlineData("""{"numbers":[7]}""")]
    [InlineData("""{"text":"Green"}""")]
    [InlineData("""{"own":7}""")]
    [InlineData("""{"vast":{"18446744073709551615":1}}""")]
    public Task A_defined_value_is_accepted(string body) => Check(body, Body);

    [Theory(DisplayName = "[SEC][UC-025] a number its enum does not define is refused wherever the body holds it")]
    [InlineData("""{"one":7}""")]
    [InlineData("""{"one":"7"}""")]
    [InlineData("""{"one":0}""")]
    [InlineData("""{"maybe":7}""")]
    [InlineData("""{"many":[1,7]}""")]
    [InlineData("""{"keyed":{"7":1}}""")]
    [InlineData("""{"keyed":{"1":7}}""")]
    [InlineData("""{"vast":{"18446744073709551614":1}}""")]
    [InlineData("""{"big":5}""")]
    [InlineData("""{"big":18446744073709551614}""")]
    [InlineData("""{"bare":{"value":7}}""")]
    [InlineData("""{"wrapped":7}""")]
    [InlineData("""{"cleared":7}""")]
    [InlineData("""{"strict":"7"}""")]
    [InlineData("""{"text":7}""")]
    [InlineData("""{"text":"7"}""")]
    public async Task An_undefined_value_is_refused(string body)
    {
        var refused = await Assert.ThrowsAsync<JsonException>(() => Check(body, Body));

        Assert.Equal(EnumValues.NotDefined, refused.Message);
    }

    [Fact(DisplayName = "[UC-025] a type the context holds no metadata for is walked as unknown")]
    public async Task A_type_without_metadata()
    {
        var options = new JsonSerializerOptions
        {
            TypeInfoResolver = JsonTypeInfoResolver.Combine(),
            Converters = { new Held<Optional<Colour>>() },
        };

        await Check("[7]", JsonTypeInfo.CreateJsonTypeInfo<int[]>(options));
        await Assert.ThrowsAsync<JsonException>(
            () => Check("7", JsonTypeInfo.CreateJsonTypeInfo<Optional<Colour>>(options)));
    }

    [Theory(DisplayName = "[UC-025] a flags enum takes a combination of its members, and zero only when a member is")]
    [InlineData(typeof(Grant), 1ul, true)]
    [InlineData(typeof(Grant), 3ul, true)]
    [InlineData(typeof(Grant), 0ul, false)]
    [InlineData(typeof(Grant), 4ul, false)]
    [InlineData(typeof(Grant), 5ul, false)]
    [InlineData(typeof(Option), 0ul, true)]
    [InlineData(typeof(Option), 5ul, true)]
    [InlineData(typeof(Option), 2ul, false)]
    [InlineData(typeof(Colour), ulong.MaxValue, true)]
    [InlineData(typeof(Colour), 3ul, false)]
    [InlineData(typeof(Huge), ulong.MaxValue, true)]
    public void Which_numbers_an_enum_takes(Type type, ulong sent, bool taken) =>
        Assert.Equal(taken, EnumValues.Defines(type, sent));

    [Fact(DisplayName = "[SEC][UC-025] the codec's enum guard holds a request body and nothing else")]
    public void The_guard_holds_only_a_request()
    {
        Assert.Equal((Colour)7, JsonLiteAdapters.DefinedEnum((Colour)7));
        Assert.Equal(Colour.Red, JsonLiteAdapters.AsRequest(() => JsonLiteAdapters.DefinedEnum(Colour.Red)));
        Assert.Equal((Grant)3, JsonLiteAdapters.AsRequest(() => JsonLiteAdapters.DefinedEnum((Grant)3)));
        Assert.Equal(Huge.Top, JsonLiteAdapters.AsRequest(() => JsonLiteAdapters.DefinedEnum(Huge.Top)));
        Assert.Throws<JsonLiteException>(
            () => JsonLiteAdapters.AsRequest(() => JsonLiteAdapters.DefinedEnum((Colour)7)));
        Assert.Throws<JsonLiteException>(
            () => JsonLiteAdapters.AsRequest(() => JsonLiteAdapters.DefinedEnum((Huge)5)));
        Assert.Equal((Colour)7, JsonLiteAdapters.DefinedEnum((Colour)7));
    }

    private const string Endpoint = """
        using System;
        using System.Collections.Generic;
        using System.Text.Json.Serialization;
        using System.Threading.Tasks;
        using Neemle.ApiLite;

        namespace Probe
        {
            public enum Phase { Open = 1, Closed = 2 }

            [JsonConverter(typeof(JsonStringEnumConverter))]
            public enum Named { Plain = 1 }

            public sealed record Sent(
                Phase Phase = Phase.Open, Phase? Later = null, List<Phase>? Steps = null, Named Named = Named.Plain);

            public sealed record Seen(string Result);

            [ApiController("phases")]
            public sealed class PhasesController
            {
                [Post("one")]
                public Task<Outcome<Seen>> Create(Sent body) => Task.FromResult(Outcome<Seen>.Ok(new Seen("kept")));
            }
        }
        """;

    private static readonly Lazy<Assembly> Rest = new(() =>
        AsTypedFixture.Load("EnumRest", Endpoint, new ApiGenerator(), new JsonCodecGenerator()));

    private static async Task<EndpointRuntimeHarness.Captured> Post(string json)
    {
        await using var services = EndpointRuntimeHarness.BaseServices(null).BuildServiceProvider();
        var endpoint = EndpointRuntimeHarness.EndpointFor(Rest.Value, "/api/v1/phases/one", services, 1);
        return await EndpointRuntimeHarness.InvokeAsync(endpoint, services, new Dictionary<string, string>(), context =>
        {
            context.Request.Method = "POST";
            context.Request.ContentType = "application/json";
            context.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(json));
        });
    }

    [Theory(DisplayName = "[UC-025] a defined enum value of a request body reaches the action")]
    [InlineData("""{"phase":2,"later":1,"steps":[1,2]}""")]
    [InlineData("""{"named":"Plain"}""")]
    [InlineData("""{"named":1}""")]
    public async Task A_defined_number_reaches_the_action(string body) =>
        Assert.Equal(200, (await Post(body)).StatusCode);

    [Theory(DisplayName = "[SEC][UC-025] an undefined enum number of a request body is an invalid JSON body")]
    [InlineData("""{"phase":7}""")]
    [InlineData("""{"phase":0}""")]
    [InlineData("""{"later":7}""")]
    [InlineData("""{"steps":[1,7]}""")]
    [InlineData("""{"named":7}""")]
    [InlineData("""{"named":"7"}""")]
    public async Task An_undefined_number_is_an_invalid_body(string body)
    {
        var answer = await Post(body);

        Assert.Equal((400, """{"error":"invalid JSON body"}"""), (answer.StatusCode, answer.Text));
    }
}
