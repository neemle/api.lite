// Proposed by the section 803 review: APIL-227, FULL, round 1, dimension Security. Source unchanged below this header.
// HELD: it can pass only by changing Architecture Decision v1 D6 on APIL-144 ("AllowedOrigins set in the services
// applies to both") or by the library checking origins itself, which the owner left to the application. APIL-144 owes
// the redesign. Never weaken or delete it.
using System.Net;
using System.Net.Http;
using System.Net.WebSockets;

var host = Environment.GetEnvironmentVariable("SERVER_HOST") ?? "server";
using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
using var handler = new SocketsHttpHandler { UseProxy = false };
using var invoker = new HttpMessageInvoker(handler);
using var socket = new ClientWebSocket();

socket.Options.HttpVersion = HttpVersion.Version20;
socket.Options.HttpVersionPolicy = HttpVersionPolicy.RequestVersionExact;
socket.Options.CollectHttpResponseDetails = true;
socket.Options.SetRequestHeader("Origin", "http://foreign.example");
socket.Options.AddSubProtocol("apilite.jsonrpc.v1");

try
{
    await socket.ConnectAsync(new Uri($"ws://{host}:8085/ws"), invoker, timeout.Token);
    Console.Error.WriteLine("FAIL: foreign origin connected despite the service origin list");
    return 1;
}
catch (WebSocketException) when (socket.HttpStatusCode == HttpStatusCode.Forbidden)
{
    Console.WriteLine("PASS: foreign origin refused with 403");
    return 0;
}
