using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Neemle.ApiLite;

// Runs delivery for a host that offers webhook events; for any other host it does nothing.
internal sealed class McpWebhookWorker(IServiceProvider services) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var options = services.GetRequiredService<ApiLiteOptions>();
        return McpEventsGate.Offered(services, options) && options.Mcp.EventDelivery.HasFlag(McpEventDelivery.Webhook)
            ? services.GetRequiredService<McpWebhookDelivery>().RunAsync(stoppingToken)
            : Task.CompletedTask;
    }
}
