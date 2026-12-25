using System.Net.Http.Headers;
using System.Text;
using Neemle.ApiLite.Tests.AuthFixtures;
using Xunit;
using static Neemle.ApiLite.Tests.DelegationLiveHost;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Integration")]
public sealed class DelegationGuardsLiveHostTests
{
    private const string Call = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\","
        + "\"params\":{\"name\":\"delegation.mine\",\"arguments\":{}}}";

    private readonly RecordingAuthenticationService recorder = new();

    [Theory(DisplayName = "[SEC][UC-031][SEC][UC-033] over HTTP a success, a failure, NoResult or a throw starts no "
        + "interactive flow on REST or MCP: zero challenge, sign-in, sign-out and forbid calls, no 3xx, no Location")]
    [InlineData("good", 200, 200, "row:mine", 2)]
    [InlineData("rejected", 401, 401, "Unauthorized", 0)]
    [InlineData("", 401, 200, "\"isError\":true", 0)]
    [InlineData("boom", 401, 401, "Unauthorized", 0)]
    public async Task No_row_starts_an_interactive_flow(
        string token, int restStatus, int toolStatus, string toolText, int ran)
    {
        var descriptor = new AuthSchemeDescriptor("jwtBearer", OpenApiSecuritySchemeObject.Http("bearer"));
        await using var live = await StartAsync(
            o => o.Auth.Use(new AspNetAuthenticationProvider(Jwt, descriptor)), services => recorder.AddTo(services));
        using var client = NotRedirecting(live.Client.BaseAddress!);

        var rest = await Send(client, new HttpRequestMessage(HttpMethod.Get, Root + "authorized"), token);
        var tool = await Send(client, ToolCall(), token);

        Assert.Equal((0, 0, 0, 0), recorder.Interactions);
        Assert.Equal((restStatus, false), (rest.Status, rest.Located));
        Assert.Equal((toolStatus, false), (tool.Status, tool.Located));
        Assert.Contains(toolText, tool.Body);
        Assert.Equal(ran == 0, tool.Body.Contains("Unauthorized", StringComparison.Ordinal));
        Assert.Equal((ran, 2), (Ran, recorder.Authentications));
    }

    private static HttpClient NotRedirecting(Uri address) =>
        new(new SocketsHttpHandler { AllowAutoRedirect = false })
        {
            BaseAddress = address,
            Timeout = TimeSpan.FromSeconds(30),
        };

    private static HttpRequestMessage ToolCall() => new(HttpMethod.Post, "/mcp")
    {
        Content = new StringContent(Call, Encoding.UTF8, "application/json"),
    };

    private static async Task<(int Status, bool Located, string Body)> Send(
        HttpClient client, HttpRequestMessage request, string token)
    {
        using (request)
        {
            if (token.Length > 0) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await client.SendAsync(request);
            var body = await response.Content.ReadAsStringAsync();
            return ((int)response.StatusCode, response.Headers.Contains("Location"), body);
        }
    }
}
