using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Integration")]
public sealed class WebhookClientDirectTests
{
    [Fact(DisplayName = "[UC-045] [APIL-171 AC1] [APIL-171 AC3] the registered client of a host verifies a TLS "
                        + "endpoint that echoes")]
    public async Task A_registered_client_verifies_an_endpoint()
    {
        using var tls = LoopbackTls.Create();
        await using var endpoint = await LoopbackMcpHost.StartAsync(_ => { }, app => app.Run(async context =>
        {
            using var reader = new StreamReader(context.Request.Body);
            var body = await reader.ReadToEndAsync();
            await context.Response.WriteAsync(body);
        }), tls);
        using var client = new McpWebhookHttpClient(new McpOptions(), tls.Validate);
        using var provider = new ServiceCollection().AddLogging()
            .AddSingleton<IMcpWebhookClient>(client).AddApiLite().BuildServiceProvider();

        var reason = await McpWebhookHandshake.VerifyAsync(
            provider.GetRequiredService<IMcpWebhookClient>(),
            new McpWebhookSigner("whsec_MfKQ9r8GKYqrTwjUPD8ILPZIo2LaLaSw"), McpRandomSource.Default,
            TimeProvider.System, endpoint.BaseAddress, "sub_0123456789abcdef", CancellationToken.None);

        Assert.Null(reason);
    }
}
