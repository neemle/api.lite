namespace Neemle.ApiLite.Tests.AuthFixtures;

internal static class LoopbackClients
{
    internal static HttpClient Client(this LoopbackMcpHost host, int seconds = 30) =>
        host.Client(TimeSpan.FromSeconds(seconds));

    internal static HttpClient Client(this LoopbackMcpHost host, TimeSpan timeout) => host.BaseAddress.Client(timeout);

    internal static HttpClient Client(this Uri baseAddress, TimeSpan timeout) =>
        new() { BaseAddress = baseAddress, Timeout = timeout };
}
