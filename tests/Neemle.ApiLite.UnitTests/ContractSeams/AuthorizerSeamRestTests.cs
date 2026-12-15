using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.EndpointRuntimeHarness;
using static Neemle.ApiLite.Tests.SeamAuthorizers;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class AuthorizerSeamRestTests
{
    private const string Route = "/api/v1/seam/guarded";
    private const string UserId = "11111111-1111-1111-1111-111111111111";

    private const string Source = """
        using System;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;

        [assembly: System.Reflection.AssemblyMetadata("Neemle.ApiLite.ModelFreePermissions.v1", "seam.read")]

        namespace SeamRest;

        public static class Reached { public static int Count; }

        [ApiController("seam")]
        public class SeamController
        {
            [Get("guarded")]
            [RequirePermission("seam.read")]
            public Task<IResult> Guarded() { Reached.Count++; return Task.FromResult(Results.Text("ran", "text/plain")); }
        }
        """;

    private static readonly Lazy<Built> Generated = new(() => Build("SeamRest", Source));

    private static Task<Captured> Send(IAuthorizer authorizer, out FieldInfo reached)
    {
        var assembly = Generated.Value.Load();
        reached = assembly.GetType("SeamRest.Reached")!.GetField("Count")!;
        reached.SetValue(null, 0);
        var services = BaseServices(UserId);
        services.AddSingleton(authorizer);
        var provider = services.BuildServiceProvider();
        var endpoint = EndpointFor(assembly, Route, provider, expectedCount: 1);
        return InvokeAsync(endpoint, provider, new Dictionary<string, string>());
    }

    [Fact(DisplayName = "[APIL-191] a guarded endpoint asks an implementation of the two-argument member only, with the "
                        + "user and the permission, and runs the action on a grant")]
    public async Task A_two_argument_implementation_grants()
    {
        var authorizer = new TwoOnly(granted: true);

        var result = await Send(authorizer, out var reached);

        Assert.Equal(200, result.StatusCode);
        Assert.Equal("ran", result.Text);
        Assert.Equal(1, (int)reached.GetValue(null)!);
        Assert.Equal([(UserId, "seam.read")], authorizer.Calls);
    }

    [Fact(DisplayName = "[APIL-191] the same implementation refusing answers 403 and the action does not run")]
    public async Task A_two_argument_implementation_refuses()
    {
        var authorizer = new TwoOnly(granted: false);

        var result = await Send(authorizer, out var reached);

        Assert.Equal(403, result.StatusCode);
        Assert.Equal("{\"error\":\"Forbidden\"}", result.Text);
        Assert.Equal(0, (int)reached.GetValue(null)!);
        Assert.Equal([(UserId, "seam.read")], authorizer.Calls);
    }
}
