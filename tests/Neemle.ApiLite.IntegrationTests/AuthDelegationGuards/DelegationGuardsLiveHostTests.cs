using Neemle.ApiLite.Tests.AuthFixtures;
using Xunit;
using static Neemle.ApiLite.Tests.AuthFixtures.DelegationFixture;
using static Neemle.ApiLite.Tests.DelegationLiveHost;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Integration")]
public sealed class DelegationGuardsLiveHostTests
{
    private readonly RecordingAuthenticationService recorder = new();

    [Theory(DisplayName = "[SEC][UC-031][SEC][UC-033] over HTTP a success, a failure, NoResult or a throw starts no "
        + "interactive flow on REST or MCP: zero challenge, sign-in, sign-out and forbid calls, no 3xx, no Location")]
    [InlineData("good", 200, 200, "row:mine", 2)]
    [InlineData("rejected", 401, 401, "Unauthorized", 0)]
    [InlineData("", 401, 200, "\"isError\":true", 0)]
    [InlineData("boom", 401, 401, "Unauthorized", 0)]
    [InlineData("nosubject", 401, 401, "Unauthorized", 0)]
    public async Task No_row_starts_an_interactive_flow(
        string token, int restStatus, int toolStatus, string toolText, int ran)
    {
        await using var live = await StartAsync(
            o => o.Auth.Use(Provider(Jwt, "jwtBearer")), services => recorder.AddTo(services));

        var rest = await live.Get(Root + "authorized", token);
        var tool = await live.Tool("delegation.mine", token);

        Assert.Equal((0, 0, 0, 0), recorder.Interactions);
        Assert.Equal(0, live.Scripts.Challenges);
        Assert.Equal((restStatus, toolStatus, 0), (rest.Status, tool.Status, recorder.Redirects));
        Assert.Contains(toolText, tool.Body);
        Assert.Equal(ran == 0, tool.Body.Contains("Unauthorized", StringComparison.Ordinal));
        Assert.Equal((ran, 2), (Ran, recorder.Authentications));
    }
}
