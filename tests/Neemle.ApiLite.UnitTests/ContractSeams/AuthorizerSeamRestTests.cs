// APIL-191 (T6b) AC2, through the emitted REST endpoint. TRANSITIONAL: APIL-184 removes both members and deletes these rows.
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

    [Fact(DisplayName = "[APIL-199] an implementation of the three-argument member only is not reached: the request "
                        + "fails with NotSupportedException naming Neemle.ApiLite.IAuthorizer and the action does not run")]
    public async Task A_three_argument_implementation_is_not_reached()
    {
        var authorizer = new ThreeOnly(granted: true);

        var thrown = await Assert.ThrowsAsync<NotSupportedException>(() => Send(authorizer, out _));

        Assert.Contains("Neemle.ApiLite.IAuthorizer", thrown.Message, StringComparison.Ordinal);
        Assert.Empty(authorizer.Calls);
        var reached = Generated.Value.Load().GetType("SeamRest.Reached")!.GetField("Count")!;
        Assert.Equal(0, (int)reached.GetValue(null)!);
    }

    [Fact(DisplayName = "[APIL-199] an implementation of both is asked the two-argument member")]
    public async Task The_two_argument_member_is_asked_when_both_exist()
    {
        var authorizer = new Both(threeAnswer: true);

        var result = await Send(authorizer, out var reached);

        Assert.Equal(403, result.StatusCode);
        Assert.Equal(0, (int)reached.GetValue(null)!);
        Assert.Empty(authorizer.ThreeCalls);
        Assert.Equal([(UserId, "seam.read")], authorizer.TwoCalls);
    }

    [Fact(DisplayName = "[APIL-191] an implementation of neither fails the request with NotSupportedException naming "
                        + "Neemle.ApiLite.IAuthorizer, and the action does not run")]
    public async Task Neither_member_fails_loudly()
    {
        var thrown = await Assert.ThrowsAsync<NotSupportedException>(() => Send(new Neither(), out _));

        Assert.Contains("Neemle.ApiLite.IAuthorizer", thrown.Message, StringComparison.Ordinal);
        var reached = Generated.Value.Load().GetType("SeamRest.Reached")!.GetField("Count")!;
        Assert.Equal(0, (int)reached.GetValue(null)!);
    }
}
