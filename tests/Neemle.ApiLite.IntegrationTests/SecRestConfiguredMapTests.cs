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

        public sealed class Thing
        {
            public string? Title { get; set; }

            [McpConfiguredMap]
            public IReadOnlyDictionary<string, object?>? Fields { get; set; }
        }

        [ApiController("things")]
        public class ThingsController
        {
            [Post("")]
            public Task<IResult> Create(Thing body) => Task.FromResult(Results.Text(
                "ran:" + (body.Fields?.Count ?? -1), "text/plain"));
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
        Assert.DoesNotContain("ran:", response.Text, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "[SEC][UC-013] scalar map values (string, number, boolean, null) and an absent map reach "
                          + "the action, so the refusals above are the map rules and not a broken fixture")]
    [InlineData("""{"title":"t","fields":{"a":1,"b":"x","c":true,"d":null}}""", "ran:4")]
    [InlineData("""{"title":"t"}""", "ran:-1")]
    public async Task Scalar_map_values_reach_the_action(string body, string expected)
    {
        var response = await Post(body);

        Assert.Equal((200, expected), (response.Status, response.Text));
    }

    private static Task<SecEndpoints.Response> Post(string body)
    {
        var sp = BaseServices(null).BuildServiceProvider();
        return SecEndpoints.SendAsync(Loaded.Value, sp, "POST", Route, null, ctx =>
        {
            ctx.Request.ContentType = "application/json";
            ctx.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body));
        });
    }
}
