// Proposed by the section 803 review: APIL-227, FULL, round 1, dimension Speed. Source unchanged below this header.
using System.Net;
using System.Net.Http;
using System.Net.WebSockets;
using System.Text;

var host = Environment.GetEnvironmentVariable("SERVER_HOST") ?? "server";
using var overall = new CancellationTokenSource(TimeSpan.FromSeconds(15));
using var handler = new SocketsHttpHandler { UseProxy = false };
using var invoker = new HttpMessageInvoker(handler);
using var socket = new ClientWebSocket();

socket.Options.HttpVersion = HttpVersion.Version20;
socket.Options.HttpVersionPolicy = HttpVersionPolicy.RequestVersionExact;
socket.Options.AddSubProtocol("apilite.jsonrpc.v1");

await socket.ConnectAsync(new Uri($"ws://{host}:8081/ws"), invoker, overall.Token);

async Task Send(string text)
{
    await socket.SendAsync(
        Encoding.UTF8.GetBytes(text).AsMemory(),
        WebSocketMessageType.Text,
        true,
        overall.Token);
}

await Send("slow 30000 backlog-close-test");
await Task.Delay(500, overall.Token);
for (var i = 0; i < 8; i++)
    await Send($"echo {i}");

await Task.Delay(500, overall.Token);
using var closeLimit = CancellationTokenSource.CreateLinkedTokenSource(overall.Token);
closeLimit.CancelAfter(TimeSpan.FromSeconds(3));

try
{
    await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", closeLimit.Token);
    Console.WriteLine("PASS: close answered within three seconds");
    return 0;
}
catch (OperationCanceledException) when (closeLimit.IsCancellationRequested)
{
    Console.Error.WriteLine("FAIL: close was not answered within three seconds");
    return 1;
}
