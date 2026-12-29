// APIL-227 (probe, never merge): the cases of the WebSocket transport probe. The exit code is 0 only when all passed.
using System.Net.Sockets;

var host = Environment.GetEnvironmentVariable("SERVER_HOST") ?? "server";
await WaitAsync(host, 8080, 8081, 8082, 8083, 8084, 8085);

Wire aloneH1 = new("alone-h1", host, 8080, false), aloneH2 = new("alone-h2", host, 8081, true);
Wire hostH1 = new("host-h1", host, 8082, false), hostH2 = new("host-h2", host, 8083, true);
Wire optionsH1 = new("options-h1", host, 8084, false), optionsH2 = new("options-h2", host, 8085, true);
Expect.ServerUp = () => UpAsync(host, 8081);

// 1. Everything over HTTP/2.
await AcceptedAsync(aloneH2);
await Cases.OriginRefusedAsync(aloneH2);
await AcceptedAsync(hostH2);
await Cases.OriginRefusedAsync(hostH2);
await Cases.HostPathAsync(hostH2);
await Cases.OwnOptionsAsync(optionsH2);
await AloneOnlyAsync(aloneH2);
await Cases.PlainGetAsync(aloneH2, aloneH2);
await Cases.SubProtocolAsync(aloneH2, aloneH2);
await Cases.BareAsync(aloneH2);
await Controls.NaiveCloseAsync(aloneH2);
await Controls.BacklogAsync(aloneH2);
await Cases.ObserveHashAsync(aloneH2, "sha1");
await Cases.ObserveHashAsync(aloneH2, "hmacsha256");

// 2. The HTTP/1.1 refusals: no socket is accepted.
await Cases.OriginRefusedAsync(aloneH1);
await Cases.OriginRefusedAsync(hostH1);
await Cases.PlainGetAsync(aloneH1, aloneH2);
await Cases.SubProtocolAsync(aloneH1, aloneH2);
await Cases.BareAsync(aloneH1);

// 3. Last, the cases that accept a socket over HTTP/1.1.
await AcceptedAsync(aloneH1);
await AcceptedAsync(hostH1);
await Cases.HostPathAsync(hostH1);
await Cases.OwnOptionsAsync(optionsH1);
await AloneOnlyAsync(aloneH1);
return Expect.Failed == 0 ? 0 : 1;

static async Task AcceptedAsync(Wire wire)
{
    await Cases.EchoAsync(wire);
    await Cases.OriginAcceptedAsync(wire);
    await Cases.PingAsync(wire);
    await Cases.CloseAsync(wire);
}

static async Task AloneOnlyAsync(Wire wire)
{
    await Cases.StubbornAsync(wire);
    await Cases.AbortAsync(wire);
    await Cases.TooBigAsync(wire);
    await Controls.NaivePingAsync(wire);
}

static async Task<bool> UpAsync(string host, int port)
{
    try
    {
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(host, port);
        return true;
    }
    catch (SocketException)
    {
        return false;
    }
}

static async Task WaitAsync(string host, params int[] ports)
{
    foreach (var port in ports)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                using var tcp = new TcpClient();
                await tcp.ConnectAsync(host, port);
                break;
            }
            catch (SocketException) when (attempt < 60)
            {
                await Task.Delay(500);
            }
        }
    }
}
