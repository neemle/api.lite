using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class LoopbackMcpHostTests
{
    [Fact(DisplayName = "[APIL-172] the host listens on loopback only, and BaseAddress carries the assigned port")]
    public async Task The_host_listens_on_loopback_only()
    {
        await using var host = await LoopbackMcpHost.StartAsync(_ => { });

        var address = Assert.Single(host.ListeningAddresses);
        var listening = new Uri(address);
        Assert.True(IPAddress.IsLoopback(IPAddress.Parse(listening.DnsSafeHost)), address);
        Assert.NotEqual(0, host.BaseAddress.Port);
        Assert.Equal(listening.Port, host.BaseAddress.Port);
    }

    [Fact(DisplayName = "[APIL-172] two hosts in one process get two ports and each answers on its own")]
    public async Task Two_hosts_get_two_ports()
    {
        await using var first = await LoopbackMcpHost.StartAsync(app => app.MapGet("/who", () => "first"));
        await using var second = await LoopbackMcpHost.StartAsync(app => app.MapGet("/who", () => "second"));
        using var client = new HttpClient();

        Assert.NotEqual(first.BaseAddress.Port, second.BaseAddress.Port);
        Assert.Equal("first", await client.GetStringAsync(new Uri(first.BaseAddress, "/who")));
        Assert.Equal("second", await client.GetStringAsync(new Uri(second.BaseAddress, "/who")));
    }

    [Fact(DisplayName = "[APIL-172] the caller's service and route configuration are both applied")]
    public async Task The_callers_configuration_is_applied()
    {
        await using var host = await LoopbackMcpHost.StartAsync(
            services => services.AddSingleton(new Greeting("hello")),
            app => app.MapGet("/greet", Greet));
        using var client = new HttpClient { BaseAddress = host.BaseAddress };

        Assert.Equal("hello", await client.GetStringAsync("/greet"));
        Assert.Equal("hello", host.Services.GetRequiredService<Greeting>().Text);
    }

    [Fact(DisplayName = "[APIL-172] dispose releases the port: nothing listens on it afterwards")]
    public async Task Dispose_releases_the_port()
    {
        var host = await LoopbackMcpHost.StartAsync(app => app.MapGet("/who", () => "up"));
        var port = host.BaseAddress.Port;
        using (var client = new HttpClient())
            Assert.Equal("up", await client.GetStringAsync(new Uri(host.BaseAddress, "/who")));

        await host.DisposeAsync();

        using var probe = new TcpClient();
        await Assert.ThrowsAsync<SocketException>(() => probe.ConnectAsync(IPAddress.Loopback, port));
    }

    private static Task Greet(HttpContext context) =>
        context.Response.WriteAsync(context.RequestServices.GetRequiredService<Greeting>().Text);

    private sealed record Greeting(string Text);
}
