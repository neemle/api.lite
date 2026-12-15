using System.Reflection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.EndpointRuntimeHarness;

namespace Neemle.ApiLite.Tests;

// Rulebook 701.4, auth bypass: an action that needs a caller (method or class [Authorize], [RequirePermission], or a
// [CurrentUser] parameter) answers 401 without one, and nothing behind that gate (admission, authorizer, action) runs.
[Trait("Layer", "Integration")]
public sealed class SecRestAuthenticationTests
{
    private static readonly Guid Caller = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Other = Guid.Parse("99999999-9999-9999-9999-999999999999");

    private const string Source = """
        using System;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;

        [assembly: System.Reflection.AssemblyMetadata("Neemle.ApiLite.ModelFreePermissions.v1", "things.write")]

        namespace SecAuth;

        public static class Marker
        {
            public static int Calls;

            public static Task<IResult> Ran(string what)
            {
                Calls++;
                return Task.FromResult(Results.Text("ran:" + what, "text/plain"));
            }
        }

        [ApiController("things")]
        public class ThingsController
        {
            [Get("method")] [Authorize]
            public Task<IResult> ByMethod() => Marker.Ran("method");

            [Get("permission")] [RequirePermission("things.write")]
            public Task<IResult> ByPermission() => Marker.Ran("permission");

            [Get("user")]
            public Task<IResult> ByUser([CurrentUser] Guid userId) => Marker.Ran("user:" + userId);

            [Get("open")]
            public Task<IResult> Open() => Marker.Ran("open");
        }

        [ApiController("secure")] [Authorize]
        public class SecureController
        {
            [Get("a")]
            public Task<IResult> A() => Marker.Ran("class");
        }
        """;

    private static readonly Lazy<Assembly> Loaded =
        new(() => Build("SecAuth", Source, declarations: TenantDeclarations.Access).Load());

    public static TheoryData<string, string> Protected => new()
    {
        { "method", "/api/v1/things/method" },
        { "permission", "/api/v1/things/permission" },
        { "user", "/api/v1/things/user" },
        { "class", "/api/v1/secure/a" },
    };

    public static TheoryData<string> ProtectedRoutes => new()
    {
        "/api/v1/things/method", "/api/v1/things/permission", "/api/v1/things/user", "/api/v1/secure/a",
    };

    [Theory(DisplayName = "[SEC][UC-004] without a caller the authenticator accepts, an action protected by method "
                          + "[Authorize], [RequirePermission], a [CurrentUser] parameter or class [Authorize] answers "
                          + "401 and neither the admission stage, the authorizer nor the action is reached")]
    [MemberData(nameof(ProtectedRoutes))]
    public async Task A_protected_action_answers_401_and_runs_nothing_behind_the_gate(string route)
    {
        var admission = new SecCountingAdmission(admits: true);
        var authorizer = new RecordingAuthorizer(granted: true);

        var response = await SecEndpoints.SendAsync(Loaded.Value, Services(null, admission, authorizer), "GET", route);

        Assert.Equal(401, response.Status);
        Assert.Equal("{\"error\":\"Unauthorized\"}", response.Text);
        Assert.Equal(0, admission.Asked);
        Assert.Empty(authorizer.Calls);
        Assert.Equal(0, response.Ran);
        Assert.DoesNotContain("ran:", response.Text, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "[SEC][UC-004] with a caller the authenticator accepts the same actions run, so the 401 "
                          + "above is the gate and not a harness that refuses everything")]
    [MemberData(nameof(Protected))]
    public async Task An_authenticated_caller_reaches_the_action(string label, string route)
    {
        var response = await SecEndpoints.SendAsync(
            Loaded.Value, Services(Caller.ToString(), new SecCountingAdmission(true), new RecordingAuthorizer(true)),
            "GET", route);

        Assert.Equal(200, response.Status);
        Assert.StartsWith("ran:" + label, response.Text, StringComparison.Ordinal);
        Assert.Equal(1, response.Ran);
    }

    [Fact(DisplayName = "[SEC][UC-004] [CurrentUser] binds the id the authenticator returned and nothing the caller "
                        + "sends: a userId in the route values, the query string or a header cannot replace it")]
    public async Task The_current_user_cannot_be_spoofed_by_the_request()
    {
        var response = await SecEndpoints.SendAsync(
            Loaded.Value, Services(Caller.ToString(), new SecCountingAdmission(true), new RecordingAuthorizer(true)),
            "GET", "/api/v1/things/user", new SecEndpoints.Input(
                new Dictionary<string, string> { ["userId"] = Other.ToString() },
                ctx =>
                {
                    ctx.Request.QueryString = new QueryString("?userId=" + Other + "&UserId=" + Other);
                    ctx.Request.Headers["X-User-Id"] = Other.ToString();
                }));

        Assert.Equal("ran:user:" + Caller, response.Text);
        Assert.Equal(1, response.Ran);
    }

    [Fact(DisplayName = "[SEC][UC-004] an action with no gate attribute never asks the authenticator, so the 401 is "
                        + "owed to the declared protection and public routes stay public")]
    public async Task A_public_action_does_not_ask_the_authenticator()
    {
        var authenticator = new SecThrowingAuthenticator();
        var services = BaseServices(null);
        services.AddSingleton<IAuthenticator>(authenticator);
        services.AddSingleton<IAuthorizer>(new RecordingAuthorizer(true));

        var response = await SecEndpoints.SendAsync(
            Loaded.Value, services.BuildServiceProvider(), "GET", "/api/v1/things/open");

        Assert.Equal("ran:open", response.Text);
        Assert.Equal(1, response.Ran);
        Assert.Equal(0, authenticator.Asked);
    }

    [Theory(DisplayName = "[SEC][UC-004] an authenticator that fails does not admit the caller: the failure propagates "
                          + "and the action is not reached")]
    [MemberData(nameof(ProtectedRoutes))]
    public async Task A_failing_authenticator_never_admits(string route)
    {
        var authenticator = new SecThrowingAuthenticator();
        var services = BaseServices(null);
        services.AddSingleton<IAuthenticator>(authenticator);
        services.AddSingleton<IAuthorizer>(new RecordingAuthorizer(true));

        await Assert.ThrowsAsync<InvalidOperationException>(() => SecEndpoints.SendAsync(
            Loaded.Value, services.BuildServiceProvider(), "GET", route));

        Assert.Equal(1, authenticator.Asked);
        Assert.Equal(0, SecProbe.Calls(Loaded.Value));
    }

    private static IServiceProvider Services(
        string? user, SecCountingAdmission admission, RecordingAuthorizer authorizer)
    {
        var services = BaseServices(user);
        services.AddSingleton<IAdmissionStage>(admission);
        services.AddSingleton<IAuthorizer>(authorizer);
        return services.BuildServiceProvider();
    }
}
