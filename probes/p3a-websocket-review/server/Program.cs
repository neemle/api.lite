// APIL-227 (probe, never merge): three hosts in one process, each the library's mapping under one host set-up.
//   8080 / 8081  alone: the host calls no UseWebSockets
//   8082 / 8083  the host calls UseWebSockets() and serves its own socket path /host
//   8084 / 8085  the host calls UseWebSockets(options) with an options object of its own, which names no origin
// The first port of a pair speaks HTTP/1.1, the second HTTP/2 without TLS. All three hosts put the same
// AllowedOrigins in the services.
using System.Security.Cryptography;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.AspNetCore.WebSockets;

// Control: the process the "crypto" command starts from this same binary, to see what one hash does in the image.
if (args is ["crypto", var algorithm])
{
    var data = "probe"u8.ToArray();
    var hash = algorithm == "sha1" ? SHA1.HashData(data) : HMACSHA256.HashData(data, data);
    Console.WriteLine(Convert.ToHexString(hash));
    return;
}

var alone = NewHost(8080);
Transport.Map(alone, "/ws", connection => connection.ReadAheadAsync());
Transport.Map(alone, "/ws-bare", connection => connection.ReadAheadAsync(), middleware: false);
Transport.Map(alone, "/ws-naive", connection => connection.OneAtATimeAsync());

var beside = NewHost(8082);
beside.UseWebSockets();
beside.Map("/host", (RequestDelegate)HostSocket.ServeAsync);
Transport.Map(beside, "/ws", connection => connection.ReadAheadAsync());

var ownOptions = NewHost(8084);
ownOptions.UseWebSockets(new WebSocketOptions());
Transport.Map(ownOptions, "/ws", connection => connection.ReadAheadAsync());

await beside.StartAsync();
await ownOptions.StartAsync();
await alone.RunAsync();

static WebApplication NewHost(int port)
{
    var builder = WebApplication.CreateSlimBuilder();
    builder.Services.AddWebSockets(options => options.AllowedOrigins.Add("http://allowed.example"));
    builder.WebHost.ConfigureKestrel(kestrel =>
    {
        kestrel.ListenAnyIP(port, listen => listen.Protocols = HttpProtocols.Http1);
        kestrel.ListenAnyIP(port + 1, listen => listen.Protocols = HttpProtocols.Http2);
    });
    return builder.Build();
}
