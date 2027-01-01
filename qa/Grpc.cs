using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.Extensions.Primitives;
using Neemle.ApiLite;

namespace AotProtocolProbe;

[ApiController("grpc")]
public sealed class GrpcProbeController
{
    public sealed record Answer(int Number);

    [Grpc]
    [Get("reading")]
    public Task<Outcome<Answer>> Read(CancellationToken ct) => Task.FromResult(Outcome<Answer>.Ok(new Answer(9)));

    [ModuleInitializer]
    internal static void Register() => Probes.Add(CallAsync);

    private static async Task CallAsync()
    {
        var request = new OperationRequest(new Dictionary<string, StringValues>(), null);
        var result = await global::Neemle.ApiLite.Generated.GrpcProbeController_Read_c0132f7d3c2ea481Call.CallAsync(
            new DefaultHttpContext(), request, CancellationToken.None);
        var value = Encoding.UTF8.GetString(result.Value ?? []);
        if (result.Status != CallStatus.Ok || value != """{"number":9}""")
            throw new InvalidOperationException($"the gRPC operation call answered {result.Status} {result.Text} {value}");
    }
}
