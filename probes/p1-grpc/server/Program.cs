// APIL-225 (probe, never merge): a hand-written unary gRPC server, no package beyond the shared framework, on one
// cleartext port set to HTTP/2 only. Actions stands for the application's controller.
using System.Collections.Concurrent;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Probe.Server;

var builder = WebApplication.CreateSlimBuilder(args);
builder.WebHost.ConfigureKestrel(kestrel => kestrel.ListenAnyIP(8080, listen => listen.Protocols = HttpProtocols.Http2));
var app = builder.Build();
ProbeService.Map(app);
app.Run();

namespace Probe.Server
{
    internal static class Actions
    {
        public const string Refusal = "Refused: 100% sure, not yours — über";

        private static readonly ConcurrentDictionary<string, string> Outcomes = new();

        public static SampleArgs Echo(SampleArgs value) => value with { Name = "echo:" + value.Name };

        public static async Task Wait(string key, int delayMs, CallInfo call, CancellationToken cancellation)
        {
            Outcomes[key] = "running";
            try
            {
                await Task.Delay(Math.Clamp(delayMs, 0, 60_000), cancellation);
                Outcomes[key] = "completed";
            }
            catch (OperationCanceledException)
            {
                Outcomes[key] = call.Cause ?? "unknown";
                Console.WriteLine($"wait {key}: the action's token fired, cause={Outcomes[key]}");
                throw;
            }
        }

        public static string Outcome(string key) => Outcomes.GetValueOrDefault(key, "none");

        public static string Contract()
        {
            using var stream = typeof(Actions).Assembly.GetManifestResourceStream("probe.proto")
                ?? throw new InvalidOperationException("probe.proto is not embedded");
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
    }
}
