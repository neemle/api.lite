// APIL-227 (probe, never merge): the cases of the WebSocket transport probe. The exit code is 0 only when all passed.
using System.Net.Sockets;

var host = Environment.GetEnvironmentVariable("SERVER_HOST") ?? "server";
await WaitAsync(host, 8080, 8081, 8082, 8083, 8084, 8085);

Wire[] alone = [new("alone-h1", host, 8080, false), new("alone-h2", host, 8081, true)];
Wire[] beside = [new("host-h1", host, 8082, false), new("host-h2", host, 8083, true)];
Wire[] ownOptions = [new("options-h1", host, 8084, false), new("options-h2", host, 8085, true)];
Wire[] library = [.. alone, .. beside];

foreach (var wire in library)
{
    await Cases.EchoAsync(wire);
    await Cases.OriginAsync(wire);
    await Cases.PingAsync(wire);
    await Cases.CloseAsync(wire);
}

foreach (var wire in beside)
{
    await Cases.HostPathAsync(wire);
}

foreach (var wire in ownOptions)
{
    await Cases.OwnOptionsAsync(wire);
}

foreach (var wire in alone)
{
    await Cases.BareAsync(wire);
    await Cases.StubbornAsync(wire);
    await Cases.AbortAsync(wire);
    await Cases.PlainGetAsync(wire);
    await Cases.SubProtocolAsync(wire);
    await Cases.TooBigAsync(wire);
    await Controls.NaivePingAsync(wire);
}

await Controls.NaiveCloseAsync(alone[0]);
await Controls.BacklogAsync(alone[0]);
return Expect.Failed == 0 ? 0 : 1;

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
