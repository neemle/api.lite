using System.Reflection;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.McpSecurityFixtures;
using static Neemle.ApiLite.Tests.McpSecurityHarness;

namespace Neemle.ApiLite.Tests;

// APIL-27 QA F1 (optional row, from QA's probe The_wrapper_alone_refuses_an_anonymous_userId). Since McpHost.Call
// refuses an anonymous caller of a private tool itself, the wrapper's own first-statement authentication check is
// reachable only by a host that calls the generated dispatcher directly. This pins that check by behaviour.
[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class McpWrapperAuthenticationAloneTests
{
    [Theory(DisplayName = "[SEC][APIL-27][F1] the generated wrapper alone refuses an anonymous user id")]
    [InlineData("mixed.auth")]
    [InlineData("mixed.perm")]
    [InlineData("mixed.current")]
    [InlineData("class.a")]
    public async Task The_wrapper_alone_refuses_an_anonymous_userId(string tool)
    {
        Reset();
        var services = new ServiceCollection();
        services.AddSingleton<IAuthorizer, McpSecurityFixtures.Authorizer>();
        services.AddSingleton<IPermissionDenialAudit, McpSecurityFixtures.Audit>();
        services.AddSingleton<ITenantAccess, McpSecurityFixtures.TenantAccessDouble>();
        services.AddSingleton<IAdmissionStage, McpSecurityFixtures.Stage>();
        using var provider = services.BuildServiceProvider();
        var host = Fixture.Registration.Create(provider);
        // The seven-parameter Dispatch the generated override is (APIL-170); the host has a second, six-parameter overload since APIL-89.
        var dispatch = typeof(McpHost).GetMethod(
            "Dispatch", BindingFlags.Instance | BindingFlags.NonPublic, null,
            [typeof(string), typeof(IServiceProvider), typeof(McpCaller), typeof(string), typeof(Guid), typeof(JsonElement), typeof(CancellationToken)],
            null)!;
        using var doc = JsonDocument.Parse("{}");

        var task = (Task<string>)dispatch.Invoke(host,
            [tool, provider, new McpCaller(null), "2", Guid.Empty, doc.RootElement.Clone(), CancellationToken.None])!;
        var answer = Read(await task);

        Assert.True(answer.IsError, answer.Wire);
        Assert.Equal("Unauthorized", answer.Text);
        Assert.Equal(0, Ran);
    }
}
