using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.ContextJsonBodyTests;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ConfiguredMapReviewTests
{
    private static ConfiguredFieldMap Bound(string json)
    {
        using var document = JsonDocument.Parse("{\"fields\":" + json + "}");
        Assert.True(McpArgs.TryConfiguredMap(document.RootElement, "fields", true, true, out var map, out var error), error);
        return (ConfiguredFieldMap)map!;
    }

    [Theory(DisplayName = "[SEC][APIL-208 AC15] a bound map is held to the kinds its marker admits, with the MCP refusal")]
    [InlineData("{\"color\":[\"red\"]}", "'fields.color' is an array")]
    [InlineData("{\"color\":[]}", "'fields.color' is an array")]
    [InlineData("{\"place\":{\"k\":\"v\"}}", "'fields.place' is an object")]
    public void A_bound_value_the_marker_does_not_admit_is_refused(string json, string named)
    {
        var body = McpArgumentValidation.ConfiguredMapBody("fields", Bound(json), false, false);

        Assert.NotNull(body);
        Assert.Equal(
            McpArgumentValidation.MapValueRefusal([named]),
            JsonDocument.Parse(body!).RootElement.GetProperty("error").GetString());
    }

    [Theory(DisplayName = "[APIL-208 AC15] a bound map passes when its marker admits the kinds it holds")]
    [InlineData("{\"a\":\"x\",\"b\":1,\"c\":true,\"d\":null}", false, false)]
    [InlineData("{\"tags\":[\"x\"]}", true, false)]
    [InlineData("{\"place\":{\"k\":\"v\"}}", false, true)]
    public void A_bound_value_the_marker_admits_passes(string json, bool arrays, bool objects) =>
        Assert.Null(McpArgumentValidation.ConfiguredMapBody("fields", Bound(json), arrays, objects));

    [Fact(DisplayName = "[SEC][APIL-208 AC15] many keys sent twice are refused in time linear in their number")]
    public void Many_repeated_keys_are_refused_quickly()
    {
        var fields = new StringBuilder("{");
        for (var i = 0; i < 200_000; i++) fields.Append(i == 0 ? "" : ",").Append($"\"k{i}\":1,\"k{i}\":1");
        using var document = JsonDocument.Parse("{\"fields\":" + fields + "}}");
        var declared = new Dictionary<string, McpArgumentValidation.McpArgumentContract>
        {
            ["fields"] = new(McpArgumentValidation.TypeObject),
        };
        var watch = Stopwatch.StartNew();

        var binder = McpArgs.TryConfiguredMap(document.RootElement, "fields", false, out _, out var error);
        var check = McpArgumentValidation.ValidateMapArguments("tool", declared, document.RootElement);

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), watch.Elapsed.ToString());
        Assert.False(binder);
        Assert.Contains("'fields.k0'", error, StringComparison.Ordinal);
        Assert.Contains("'fields.k0'", check, StringComparison.Ordinal);
    }

    private static Task<ConfiguredMapBody> Read(byte[] body, string? contentType) =>
        ConfiguredMapBody.ReadAsync(Request(body, contentType), "fields", false, false);

    [Theory(DisplayName = "[SEC][APIL-208 AC15] a self-read body that sends a member twice is unreadable")]
    [InlineData("{\"fields\":{\"a\":\"x\"},\"fields\":{}}")]
    [InlineData("{\"fields\":{\"a\":\"x\"},\"fields\":null}")]
    [InlineData("{\"name\":1,\"name\":2}")]
    [InlineData("{\"other\":[{\"x\":1,\"x\":2}]}")]
    public async Task A_repeated_member_of_a_self_read_body_is_unreadable(string body)
    {
        var read = await Read(Encoding.UTF8.GetBytes(body), "application/json");

        Assert.Equal((ConfiguredMapBodyStatus.Unreadable, null), (read.Status, read.Value));
    }

    [Theory(DisplayName = "[SEC][APIL-208 AC15] a self-read body is read in its declared charset")]
    [InlineData("iso-8859-1")]
    [InlineData("utf-16")]
    [InlineData("utf8")]
    public async Task A_self_read_body_is_read_in_its_charset(string charset)
    {
        var encoding = Encoding.GetEncoding(charset == "utf8" ? "utf-8" : charset);

        var read = await Read(encoding.GetBytes("{\"fields\":{\"a\":\"é\"}}"), CharsetRows.Json(charset));

        Assert.Equal((ConfiguredMapBodyStatus.Supplied, (object?)"é"), (read.Status, read.Value!["a"]));
    }

    [Theory(DisplayName = "[SEC][APIL-208 AC15] a self-read body in a charset it cannot be read in is unreadable")]
    [InlineData("bogus")]
    [InlineData("utf-7")]
    public async Task A_self_read_body_in_an_unknown_charset_is_unreadable(string charset)
    {
        var read = await Read(Encoding.UTF8.GetBytes("{}"), CharsetRows.Json(charset));

        Assert.Equal(ConfiguredMapBodyStatus.Unreadable, read.Status);
    }

    [Fact(DisplayName = "[APIL-208 AC15] an aborted request stops the self-read")]
    public async Task An_aborted_self_read_stops()
    {
        var request = Request(Encoding.UTF8.GetBytes("{}"), "application/json");
        request.HttpContext.RequestAborted = new CancellationToken(true);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => ConfiguredMapBody.ReadAsync(request, "fields", false, false));
    }

    private const string Source = """
        using System.Collections.Generic;
        using System.Text.Json.Serialization;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;
        namespace J
        {
            public class Marked
            {
                [McpConfiguredMap] public virtual IReadOnlyDictionary<string, object?>? Over { get; set; }
                [McpConfiguredMap] public IReadOnlyDictionary<string, object?>? Kept { get; set; }
            }
            public sealed class Item : Marked
            {
                [McpConfiguredMap(AllowsStringArrayValues = true)]
                public override IReadOnlyDictionary<string, object?>? Over { get; set; }
            }
            public record struct Slim([property: McpConfiguredMap] IReadOnlyDictionary<string, object?>? Fields);
            [JsonSerializable(typeof(Item))] [JsonSerializable(typeof(Slim?))]
            public sealed partial class Ctx : JsonSerializerContext { }
            [ApiController("items")]
            public sealed class Items
            {
                [Post("make")] public Task<IResult> Make(Item body) => throw new System.NotImplementedException();
                [Post("slim")] public Task<IResult> Narrow(Slim? slim) => throw new System.NotImplementedException();
            }
        }
        """;

    private static string Endpoints(string mode) =>
        GeneratorCompileHarness.Flat(GeneratorCompileHarness.Run(
                GeneratorCompileHarness.Compile("Marked", Source, GeneratorCompileHarness.ShippedReferences()),
                new BuildProperties(new Dictionary<string, string> { ["build_property.ApiLiteJson"] = mode }),
                new ApiGenerator())
            .Text("ApiLite.Endpoints.g.cs"));

    [Theory(DisplayName = "[SEC][APIL-208 AC15] an inherited container and one of a nullable struct body are checked")]
    [InlineData("jsonlite")]
    [InlineData("stj")]
    public void Inherited_and_wrapped_containers_are_checked(string mode)
    {
        var code = Endpoints(mode);

        Assert.Contains("ConfiguredMapBody(\"over\", body.Over, true, false)", code);
        Assert.Contains("ConfiguredMapBody(\"kept\", body.Kept, false, false)", code);
        Assert.Contains("ConfiguredMapBody(\"fields\", slim.Value.Fields, false, false)", code);
        Assert.Equal(3, code.Split("ConfiguredMapBody(").Length - 1);
    }

    [Fact(DisplayName = "[SEC][APIL-208 AC14] the System.Text.Json read answers any failure to read the body with 400")]
    public void The_context_read_catches_every_read_failure()
    {
        const string Filtered = "catch (global::System.Exception __failure) when (__failure is not "
            + "global::System.OperationCanceledException and not global::System.IO.IOException)";

        Assert.Contains(Filtered, Endpoints("stj"));
        Assert.DoesNotContain(Filtered, Endpoints("jsonlite"));
    }
}
