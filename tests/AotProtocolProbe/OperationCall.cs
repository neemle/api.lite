using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;
using Neemle.ApiLite;

namespace AotProtocolProbe;

[ApiController("probe")]
public sealed class ProbeController
{
    public sealed record Reading(int Number, string Token);

    [Grpc]
    [Get("reading")]
    public Task<Outcome<Reading>> Read(CancellationToken ct) =>
        Task.FromResult(Outcome<Reading>.Ok(new Reading(7, ct.CanBeCanceled ? "call" : "none")));

    [ModuleInitializer]
    internal static void Register() => Probes.Add(CallAsync);

    private static async Task CallAsync()
    {
        using var token = new CancellationTokenSource();
        await using var services = new ServiceCollection()
            .AddSingleton<IAdmissionStage, OpenAdmissionStage>()
            .BuildServiceProvider();
        var request = new OperationRequest(new Dictionary<string, StringValues>(), null);
        var result = await global::Neemle.ApiLite.Generated.ProbeController_Read_15ec98fa65cd45e1Call.CallAsync(
            new DefaultHttpContext { RequestServices = services }, request, token.Token);
        var value = Encoding.UTF8.GetString(result.Value ?? []);
        if (result.Status != CallStatus.Ok || value != """{"number":7,"token":"call"}""")
            throw new InvalidOperationException($"the operation call answered {result.Status} {result.Text} {value}");
    }
}
