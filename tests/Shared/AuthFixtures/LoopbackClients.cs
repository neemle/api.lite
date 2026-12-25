namespace Neemle.ApiLite.Tests.AuthFixtures;

internal static class LoopbackClients
{
    internal static HttpClient Client(this LoopbackMcpHost host, int seconds = 30) =>
        new() { BaseAddress = host.BaseAddress, Timeout = TimeSpan.FromSeconds(seconds) };
}
