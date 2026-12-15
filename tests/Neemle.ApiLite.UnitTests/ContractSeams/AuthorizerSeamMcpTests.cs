using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.McpSecurityFixtures;
using static Neemle.ApiLite.Tests.McpSecurityHarness;
using static Neemle.ApiLite.Tests.SeamAuthorizers;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class AuthorizerSeamMcpTests
{
    private const string Caller = "11111111-1111-1111-1111-111111111111";

    private static readonly Lazy<Built> Seam = new(() => Compile(DeclaredPlainVariant("""
        public class SeamTools
        {
            [RequirePermission("seam.write")]
            [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
            [McpTool("seam.perm", Description = "perm", Mask = "Masked answer",
                View = typeof(ThingView), Serialized = typeof(SecJson))]
            public Task<Outcome<Thing>> Perm() => Act.Run();
        }
        """), loaded: true));

    private static Answer Call(IAuthorizer authorizer)
    {
        Reset();
        using var provider = new ServiceCollection()
            .AddSingleton(authorizer)
            .AddSingleton<DeclaredAccess>()
            .AddSingleton<DeclaredAudit>()
            .BuildServiceProvider();
        using var request = System.Text.Json.JsonDocument.Parse(
            """{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"seam.perm","arguments":{}}}""");
        var wire = Seam.Value.Registration.Create(provider)
            .AnswerAsync("tools/call", request.RootElement.Clone(), "2", new McpCaller(Caller), provider,
                new ApiLiteOptions())
            .GetAwaiter().GetResult();
        return Read(wire);
    }

    [Fact(DisplayName = "[APIL-191] a tool asks an implementation of the two-argument member only, with the user and the "
                        + "permission, and runs on a grant")]
    public void A_two_argument_implementation_grants()
    {
        var authorizer = new TwoOnly(granted: true);

        var answer = Call(authorizer);

        Assert.False(answer.IsError, answer.Wire);
        Assert.Equal(1, Ran);
        Assert.Equal([(Caller, "seam.write")], authorizer.Calls);
    }

    [Fact(DisplayName = "[APIL-191] the same implementation refusing answers Forbidden and the tool does not run")]
    public void A_two_argument_implementation_refuses()
    {
        var authorizer = new TwoOnly(granted: false);

        var answer = Call(authorizer);

        Assert.True(answer.IsError, answer.Wire);
        Assert.Equal("Forbidden", answer.Text);
        Assert.Equal(0, Ran);
        Assert.Equal([(Caller, "seam.write")], authorizer.Calls);
    }
}
