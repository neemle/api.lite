using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.EndpointRuntimeHarness;

namespace Neemle.ApiLite.Tests;

// Rulebook 701.4, input abuse on a REST body that carries a configured map: a value that is
// not a scalar is refused 400 before the action runs, so the action never stores one.
[Trait("Layer", "Integration")]
public sealed class SecRestConfiguredMapTests
{
    private const string Route = "/api/v1/things";

    private const string Source = """
        using System;
        using System.Collections.Generic;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;

        namespace SecMap;

        public static class Marker
        {
            public static int Calls;
        }

        public sealed class Thing
        {
            public string? Title { get; set; }

            [McpConfiguredMap]
            public IReadOnlyDictionary<string, object?>? Fields { get; set; }
        }

        public sealed record Rich(string? Title, FieldObjectValue? Place, ConfiguredFieldMap? Map);

        [ApiController("things")]
        public class ThingsController
        {
            [Post("")]
            public Task<IResult> Create(Thing body)
            {
                Marker.Calls++;
                return Task.FromResult(Results.Text("ran:" + (body.Fields?.Count ?? -1), "text/plain"));
            }

            [Post("rich")]
            public Task<IResult> CreateRich(Rich body)
            {
                Marker.Calls++;
                var place = body.Place is null ? "-" : "place";
                var map = body.Map is null ? "-" : string.Join(",", body.Map.Keys);
                return Task.FromResult(Results.Text("ran:" + body.Title + ":" + place + ":" + map, "text/plain"));
            }
        }
        """;

    private static readonly Lazy<Assembly> Loaded = new(() =>
    {
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("SecMap", Source, GeneratorCompileHarness.PlatformReferences()),
            new ApiGenerator(), new JsonCodecGenerator());
        AssertNoErrors("generator", run.Diagnostics);
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        return assembly;
    });

    public static TheoryData<string, string> Refused => new()
    {
        { """{"title":"t","fields":{"color":["red"]}}""", "fields.color" },
        { """{"title":"t","fields":{"place":{"lat":1}}}""", "fields.place" },
    };

    [Theory(DisplayName = "[SEC][UC-013] a configured map that holds an array or an object is refused 400 and the "
                          + "action is not run")]
    [MemberData(nameof(Refused))]
    public async Task A_non_scalar_map_value_is_refused(string body, string names)
    {
        var response = await Post(body);

        Assert.Equal(400, response.Status);
        Assert.StartsWith("{\"error\":\"", response.Text, StringComparison.Ordinal);
        Assert.Contains(names, response.Text, StringComparison.Ordinal);
        Assert.Equal(0, response.Ran);
        Assert.DoesNotContain("ran:", response.Text, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "[SEC][UC-013] scalar map values (string, number, boolean, null) and an absent map reach "
                          + "the action, so the refusals above are the map rules and not a broken fixture")]
    [InlineData("""{"title":"t","fields":{"a":1,"b":"x","c":true,"d":null}}""", "ran:4")]
    [InlineData("""{"title":"t"}""", "ran:-1")]
    public async Task Scalar_map_values_reach_the_action(string body, string expected)
    {
        var response = await Post(body);

        Assert.Equal((200, expected, 1), (response.Status, response.Text, response.Ran));
    }

    private const string RichRoute = "/api/v1/things/rich";

    private static readonly string U = "\\" + "u";

    public static TheoryData<string, bool> BadBytes => new()
    {
        { "place", true }, { "place", false }, { "map", true }, { "map", false },
    };

    [Theory(DisplayName = "[SEC][UC-013] invalid UTF-8 in a key or a value of an object-valued or configured-map "
                          + "member is refused 400, not an unhandled exception, and the action does not run")]
    [MemberData(nameof(BadBytes))]
    public async Task Invalid_utf8_inside_an_adapter_member_is_refused(string member, bool inKey)
    {
        byte[] bad = [0xC3, 0x28];
        byte[] head = Encoding.ASCII.GetBytes("{\"" + member + "\":{\"k");
        byte[] close = Encoding.ASCII.GetBytes("\"}}");
        byte[] tail = inKey
            ? [.. bad, .. Encoding.ASCII.GetBytes("\":\"v"), .. close]
            : [.. Encoding.ASCII.GetBytes("\":\"v"), .. bad, .. close];

        var response = await PostBytes(RichRoute, [.. head, .. tail]);

        Assert.Equal(400, response.Status);
        Assert.Equal(0, response.Ran);
        Assert.DoesNotContain("ran:", response.Text, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "[SEC][UC-013] well-formed object-valued and configured-map members reach the action, so the "
                          + "refusal above is the UTF-8 check")]
    [InlineData("""{"title":"t","place":{"k":"v"}}""", "ran:t:place:-")]
    [InlineData("""{"title":"t","map":{"k":"v"}}""", "ran:t:-:k")]
    public async Task Well_formed_adapter_members_reach_the_action(string body, string expected)
    {
        var response = await Post(body, RichRoute);

        Assert.Equal((200, expected, 1), (response.Status, response.Text, response.Ran));
    }

    [Theory(DisplayName = "[SEC][UC-013] a malformed or lone-surrogate escape in a key of those members is refused "
                          + "400 and the action does not run")]
    [InlineData(0)]
    [InlineData(1)]
    public async Task A_bad_escape_inside_an_adapter_member_is_not_an_exception(int which)
    {
        var key = which == 0 ? "a" + U + "00zz" : "a" + U + "d800";

        var response = await Post("{\"title\":\"t\",\"place\":{\"" + key + "\":1}}", RichRoute);

        Assert.Equal(400, response.Status);
        Assert.Equal(0, response.Ran);
        Assert.DoesNotContain("ran:", response.Text, StringComparison.Ordinal);
    }

    private static Task<SecEndpoints.Response> Post(string body, string route = Route) =>
        PostBytes(route, Encoding.UTF8.GetBytes(body));

    private static Task<SecEndpoints.Response> PostBytes(string route, byte[] body)
    {
        var sp = BaseServices(null).BuildServiceProvider();
        return SecEndpoints.SendAsync(Loaded.Value, sp, "POST", route, ctx =>
        {
            ctx.Request.ContentType = "application/json";
            ctx.Request.Body = new MemoryStream(body);
        });
    }
}
