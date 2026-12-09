using System.Net;
using System.Security.Authentication;
using Microsoft.AspNetCore.Builder;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class LoopbackTlsHostTests
{
    private static readonly DateTimeOffset LongAgo = new(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact(DisplayName = "[APIL-173] a TLS host answers 200 to a client that trusts its certificate by thumbprint")]
    public async Task A_tls_host_answers_a_client_that_trusts_its_thumbprint()
    {
        using var tls = LoopbackTls.Create();
        await using var host = await LoopbackMcpHost.StartAsync(Serve, tls);
        using var client = new HttpClient(tls.CreateClientHandler());

        using var response = await client.GetAsync(new Uri(host.BaseAddress, "/who"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("https", host.BaseAddress.Scheme);
        Assert.Equal("tls", await response.Content.ReadAsStringAsync());
    }

    [Theory(DisplayName = "[APIL-173] every name in the certificate passes the name check")]
    [InlineData("127.0.0.1")]
    [InlineData("localhost")]
    public async Task The_names_of_the_certificate_pass(string targetHost)
    {
        using var tls = LoopbackTls.Create();
        await using var host = await LoopbackMcpHost.StartAsync(Serve, tls);
        using var client = new HttpClient(tls.CreateClientHandler());

        using var response = await client.SendAsync(Named(host, targetHost));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact(DisplayName = "[APIL-173] a host serving another ephemeral certificate is refused by the callback")]
    public async Task A_host_with_another_certificate_is_refused()
    {
        using var trusted = LoopbackTls.Create();
        using var served = LoopbackTls.Create();
        await using var host = await LoopbackMcpHost.StartAsync(Serve, served);
        using var client = new HttpClient(trusted.CreateClientHandler());

        await RefusedByValidation(client.GetAsync(new Uri(host.BaseAddress, "/who")));
    }

    [Fact(DisplayName = "[APIL-173] a hostname outside the certificate names is refused by the callback")]
    public async Task A_hostname_outside_the_names_is_refused()
    {
        using var tls = LoopbackTls.Create();
        await using var host = await LoopbackMcpHost.StartAsync(Serve, tls);
        using var client = new HttpClient(tls.CreateClientHandler());

        await RefusedByValidation(client.SendAsync(Named(host, "not-in-the-names.example")));
    }

    [Fact(DisplayName = "[APIL-173] an expired certificate is refused by the callback")]
    public async Task An_expired_certificate_is_refused()
    {
        using var expired = LoopbackTls.Create(LongAgo, LongAgo.AddDays(1));
        await using var host = await LoopbackMcpHost.StartAsync(Serve, expired);
        using var client = new HttpClient(expired.CreateClientHandler());

        await RefusedByValidation(client.GetAsync(new Uri(host.BaseAddress, "/who")));
    }

    [Fact(DisplayName = "[APIL-173] a client with the default validation does not trust the certificate")]
    public async Task The_default_validation_does_not_trust_the_certificate()
    {
        using var tls = LoopbackTls.Create();
        await using var host = await LoopbackMcpHost.StartAsync(Serve, tls);
        using var client = new HttpClient();

        await RefusedByValidation(client.GetAsync(new Uri(host.BaseAddress, "/who")));
    }

    private static HttpRequestMessage Named(LoopbackMcpHost host, string name)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, new Uri(host.BaseAddress, "/who"));
        request.Headers.Host = name;
        return request;
    }

    private static void Serve(WebApplication app) => app.MapGet("/who", () => "tls");

    private static async Task RefusedByValidation(Task<HttpResponseMessage> request)
    {
        var failure = await Assert.ThrowsAsync<HttpRequestException>(() => request);
        Assert.IsType<AuthenticationException>(failure.InnerException);
    }
}
