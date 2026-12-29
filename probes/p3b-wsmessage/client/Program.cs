// APIL-228 (probe, never merge): the cases of the per-message context probe. The exit code is 0 only when all passed.
using System.Net.Sockets;

var host = Environment.GetEnvironmentVariable("SERVER_HOST") ?? "server";
await WaitAsync(host, 8080, 8081, 8082, 8083, 8084, 8085, 8086, 8087);

Wire libH1 = new("lib-h1", host, 8080, false), libH2 = new("lib-h2", host, 8081, true);
Wire schemeH1 = new("scheme-h1", host, 8082, false), schemeH2 = new("scheme-h2", host, 8083, true);
Wire userH1 = new("user-h1", host, 8084, false), userH2 = new("user-h2", host, 8085, true);
Wire staticH2 = new("static-h2", host, 8087, true);
Expect.ServerUp = () => UpAsync(host, 8081);

// 1. D6 as written, AC2 to AC6 with a provider of the library.
foreach (var wire in new[] { libH2, libH1 })
{
    await Expect.CaseAsync($"fresh-items-and-scope-{wire.Name}", token => Cases.FreshAsync(wire, "/ws", token));
    await Expect.CaseAsync($"revoked-refused-{wire.Name}", token => Cases.RevokedAsync(wire, "/ws", token));
    await Expect.CaseAsync($"accessor-{wire.Name}", token => Cases.AccessorAsync(wire, "/ws", token));
    await Expect.CaseAsync($"response-write-{wire.Name}", token => Cases.ResponseAsync(wire, "/ws", token));
    await Expect.CaseAsync($"close-fires-token-{wire.Name}", token => Cases.CloseAsync(wire, "/ws", token));
    await Expect.CaseAsync($"abort-fires-token-{wire.Name}", token => Cases.AbortAsync(wire, "/ws", token));
}

// 2. AC3 with a host that uses an ASP.NET authentication handler, in its two shapes.
foreach (var wire in new[] { schemeH2, schemeH1, userH2, userH1 })
{
    await Expect.CaseAsync($"revoked-refused-{wire.Name}", token => Cases.RevokedAsync(wire, "/ws", token));
}

// 3. The same checks against planted mutants: each has to fail, and for the stated reason.
static bool Has(string seen, params string[] parts) =>
    parts.All(part => seen.Contains(part, StringComparison.Ordinal));
static bool Accepted(string seen) => Has(seen, "after revocation: user ",
    "a new connection with the revoked credential: refused Unauthenticated");

await Expect.MutantAsync("mutant-shared-context-state", token => Cases.FreshAsync(libH2, "/ws-shared", token),
    seen => Has(seen, "items=seen", "dictionary=reused", "previous=alive"));
await Expect.MutantAsync("mutant-shared-context-revoked", token => Cases.RevokedAsync(libH2, "/ws-shared", token),
    Accepted);
await Expect.MutantAsync("mutant-shared-context-revoked-scheme",
    token => Cases.RevokedAsync(schemeH2, "/ws-shared", token), Accepted);
await Expect.MutantAsync("mutant-restored-accessor", token => Cases.AccessorAsync(libH2, "/ws-restore", token),
    seen => seen.Split("call-loop=nothing receive-loop=nothing").Length == 3);
await Expect.MutantAsync("mutant-uncleared-accessor", token => Cases.AccessorAsync(libH2, "/ws-uncleared", token),
    seen => Has(seen, "a task the message forked sees the finished message"));
await Expect.MutantAsync("mutant-static-accessor", token => Cases.AccessorAsync(staticH2, "/ws", token),
    seen => Has(seen, "own-after=False"));
await Expect.MutantAsync("mutant-shared-response", token => Cases.ResponseAsync(libH2, "/ws-shared-response", token),
    seen => Has(seen, "AC5:") && !Has(seen, "Canceled")
        && (Has(seen, "connection broke:") || Has(seen, "write answered 'refused Internal'")));
await Expect.MutantAsync("mutant-unlinked-token", token => Cases.CloseAsync(libH2, "/ws-unlinked", token),
    seen => Has(seen, "after the close the action outcome 'running'"));

// 4. Observations for ARCH: they pass and fail nothing.
foreach (var wire in new[] { userH2, userH1 })
{
    await Expect.ObserveAsync($"inherited-features-{wire.Name}",
        token => Cases.AskOnceAsync(wire, "/ws", "features", token));
    await Expect.ObserveAsync($"own-empty-user-{wire.Name}", token => Cases.RevokedAsync(wire, "/ws-own-user", token));
    await Expect.ObserveAsync($"authenticated-per-message-{wire.Name}",
        token => Cases.RevokedAsync(wire, "/ws-reauth", token));
}

await Expect.ObserveAsync("principal-set-in-a-message-user-h2",
    token => Cases.TwoAsync(userH2, "/ws", "set-principal", "whoami", token));
await Expect.ObserveAsync("principal-set-in-a-message-authenticated-per-message-user-h2",
    token => Cases.TwoAsync(userH2, "/ws-reauth", "set-principal", "whoami", token));
await Expect.ObserveAsync("request-header-set-in-a-message-lib-h2",
    token => Cases.TwoAsync(libH2, "/ws", "set-header", "header", token));
await Expect.ObserveAsync("register-for-dispose-lib-h2", token => Cases.RegisterDisposeAsync(libH2, "/ws", token));
await Expect.ObserveAsync("message-abort-lib-h2", token => Cases.MessageAbortAsync(libH2, "/ws", token));
return Expect.Failed == 0 ? 0 : 1;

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
