using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Integration")]
public sealed class ChallengeHttpTests
{
    private const string Legacy = WireText.LegacyEra;
    private const string Modern = WireText.ModernEra;
    private const string Protected = "/api/v1/challenge/protected";
    private const string Metadata = WireText.MetadataParameter;

    private static AuthSchemeDescriptor Scoped() => MetadataHost.Descriptor("oauth2");

    private static AuthSchemeDescriptor Unscoped() => new("only", Scoped().SecurityScheme);

    private static async Task<(HttpStatusCode Status, string? Challenge)> Send(
        AuthSchemeDescriptor descriptor, AuthResult answer, HttpRequestMessage request)
    {
        await using var host = await MetadataHost.StartMapped(
            o => o.Auth.Use(new MetadataHost.Described(descriptor, answer)),
            app =>
            {
                ApiLiteRegistry.Register(new ApiLiteModule(
                    "apil140", routes => routes.MapGet(Protected, ApiHelpers.Unauthorized), "\"/p\":{}", "\"S\":{}"));
                app.MapApiLite();
            });
        using var client = MetadataHost.Client(host);
        using var owned = request;
        using var response = await client.SendAsync(owned);
        var challenge = response.Headers.NonValidated.TryGetValues("WWW-Authenticate", out var values)
            ? values.ToString()
            : null;
        return (response.StatusCode, challenge);
    }

    private static HttpRequestMessage Post(string era)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent(WireText.ToolsList, Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "presented");
        if (era == Legacy) return request;
        request.Content = new StringContent(ModernMeta.Complete(WireText.ToolsList), Encoding.UTF8, "application/json");
        request.Headers.Add(McpJsonRpc.ProtocolVersionHeader, McpJsonRpc.ModernProtocolVersion);
        request.Headers.Add(McpRequestHeaderChecks.MethodHeader, "tools/list");
        return request;
    }

    [Theory(DisplayName = "[SEC][UC-032] [APIL-140 AC1] [APIL-140 AC7] over real HTTP a rejected credential on "
        + "POST /mcp answers 401 with the exact challenge in both eras, a forged Host header changing nothing")]
    [InlineData(Legacy, false)]
    [InlineData(Modern, false)]
    [InlineData(Legacy, true)]
    [InlineData(Modern, true)]
    public async Task A_rejected_credential_is_challenged(string era, bool forged)
    {
        var request = Post(era);
        if (forged) request.Headers.Host = "evil.example";

        var (status, challenge) = await Send(Unscoped(), AuthResult.Failed(), request);

        Assert.Equal(HttpStatusCode.Unauthorized, status);
        Assert.Equal("Bearer error=\"invalid_token\", " + Metadata, challenge);
    }

    [Theory(DisplayName = "[SEC][UC-032] [APIL-140 AC1] over real HTTP an anonymous POST /mcp is served with no "
        + "header, in both eras")]
    [InlineData(Legacy)]
    [InlineData(Modern)]
    public async Task An_anonymous_caller_is_served(string era)
    {
        var request = Post(era);
        request.Headers.Authorization = null;

        var (status, challenge) = await Send(Scoped(), AuthResult.Anonymous(), request);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Null(challenge);
    }

    [Theory(DisplayName = "[SEC][UC-033] [APIL-140 AC3] over real HTTP a REST 401 carries the challenge without "
        + "resource_metadata, with invalid_token only for a rejected credential")]
    [InlineData(false, "Bearer scope=\"read write\"")]
    [InlineData(true, "Bearer error=\"invalid_token\", scope=\"read write\"")]
    public async Task A_rest_401_is_challenged(bool rejected, string expected)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, Protected);
        var answer = rejected ? AuthResult.Failed() : AuthResult.Anonymous();

        var (status, challenge) = await Send(Scoped(), answer, request);

        Assert.Equal(HttpStatusCode.Unauthorized, status);
        Assert.Equal(expected, challenge);
    }
}
