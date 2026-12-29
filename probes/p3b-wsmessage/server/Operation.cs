// APIL-228 (probe, never merge): the stand-in for the operation call of D1 and the actions behind it. MapApiLite maps
// this one endpoint, so the library's own AuthChainStep runs in front of it as in front of a generated action, and the
// caller is asked the way the generated code asks: IAuthenticator.Authenticate.
using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Claims;
using Neemle.ApiLite;

static class Operation
{
    public const string Path = "/probe/operation";
    public const string Words = "probe.words";
    public const string Reply = "probe.reply";
    public const string Mark = "probe.mark";
    public const string ConnectionMark = "probe.connection";
    public const string After = "probe.after";

    private static readonly ConcurrentDictionary<string, string> Outcomes = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, Gate> Gates = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, IDictionary<object, object?>> Dictionaries =
        new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, (string Owner, TaskCompletionSource Release, Task<string> Seen)>
        Forks = new(StringComparer.Ordinal);

    public static void Map(IEndpointRouteBuilder endpoints) =>
        endpoints.MapPost(Path, (HttpContext context, CancellationToken token) => InvokeAsync(context, token));

    private static async Task InvokeAsync(HttpContext context, CancellationToken token)
    {
        var words = (string[])context.Items[Words]!;
        var user = context.RequestServices.GetRequiredService<IAuthenticator>().Authenticate(context);
        context.Items[Reply] = user is null ? "refused Unauthenticated" : await RunAsync(words, user, context, token);
    }

    private static async Task<string> RunAsync(string[] words, string user, HttpContext context, CancellationToken token) =>
        words[0] switch
        {
            "whoami" => $"user {user}",
            "state" => State(words[1], context),
            "overlap" => await OverlapAsync(words[1], context, token),
            "after" => (string)context.Items[After]!,
            "write" => await WriteAsync(context),
            "abort" => Abort(context),
            "fork" => Fork(words[1], context),
            "forked" => await ForkedAsync(words[1]),
            "set-principal" => SetPrincipal(context),
            "set-header" => SetHeader(context),
            "header" => $"header '{context.Request.Headers["x-probe-request"]}'",
            "features" => "features",
            "register-dispose" => RegisterDispose(words[1], context),
            "disposed" => Disposals.Seen(words[1]) ? "disposed" : "not disposed",
            "slow" => await SlowAsync(int.Parse(words[1], CultureInfo.InvariantCulture), words[2], token),
            "outcome" => Outcomes.GetValueOrDefault(words[1], "none"),
            _ => "refused BadRequest",
        };

    private static string State(string previous, HttpContext context)
    {
        var items = context.Items.ContainsKey(Mark) || context.Items.ContainsKey(ConnectionMark) ? "seen" : "fresh";
        context.Items[Mark] = true;
        var scoped = context.RequestServices.GetRequiredService<ScopedProbe>();
        var before = previous == "-" ? "none" : Disposals.Seen(previous) ? "disposed" : "alive";
        var dictionary = Dictionaries.TryGetValue(previous, out var held) && ReferenceEquals(held, context.Items)
            ? "reused"
            : "new";
        Dictionaries[scoped.Id] = context.Items;
        return $"items={items} dictionary={dictionary} scoped={scoped.Id} previous={before}";
    }

    // A task that outlives the call keeps the execution flow of the message, and with it the accessor's holder.
    private static string Fork(string id, HttpContext context)
    {
        var accessor = context.RequestServices.GetRequiredService<IHttpContextAccessor>();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Forks[id] = (context.TraceIdentifier, release, Task.Run(async () =>
        {
            await release.Task;
            return accessor.HttpContext is not { } held ? "nothing"
                : ReferenceEquals(held, context) ? "the finished message"
                : "another";
        }));
        return "forked";
    }

    private static async Task<string> ForkedAsync(string id)
    {
        var (_, release, seen) = Forks[id];
        Forks.TryRemove(id, out _);
        release.SetResult();
        return $"a task the message forked sees {await seen}";
    }

    // The forks a connection left behind would keep their message contexts reachable.
    public static void Abandon(string owner)
    {
        foreach (var (id, fork) in Forks)
        {
            if (fork.Owner == owner && Forks.TryRemove(id, out _))
            {
                fork.Release.TrySetCanceled();
            }
        }
    }

    private static string SetPrincipal(HttpContext context)
    {
        context.User = new ClaimsPrincipal(
            new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "set-by-a-message")], "probe"));
        return "set";
    }

    private static string SetHeader(HttpContext context)
    {
        context.Request.Headers["x-probe-request"] = "set by a message";
        return "set";
    }

    // AC4: two calls of two connections are held until both run, and again until both have read, so each reads the
    // accessor while the other's context exists and is still set.
    private static async Task<string> OverlapAsync(string gate, HttpContext context, CancellationToken token)
    {
        var accessor = context.RequestServices.GetRequiredService<IHttpContextAccessor>();
        var before = ReferenceEquals(accessor.HttpContext, context);
        await Gates.GetOrAdd(gate, _ => new Gate()).ArriveAsync(token);
        await Task.Yield();
        var after = ReferenceEquals(accessor.HttpContext, context);
        await Gates.GetOrAdd(gate + "/read", _ => new Gate()).ArriveAsync(token);
        return $"own-before={before} own-after={after}";
    }

    // What an admission stage does when it answers by itself (D7): status, header and body on the Response it is given.
    private static async Task<string> WriteAsync(HttpContext context)
    {
        if (!context.Response.HasStarted)
        {
            context.Response.StatusCode = StatusCodes.Status418ImATeapot;
            context.Response.Headers["x-probe"] = "written";
        }

        await context.Response.WriteAsync("raw bytes of the action", context.RequestAborted);
        await context.Response.CompleteAsync();
        return "written";
    }

    private static string Abort(HttpContext context)
    {
        context.Abort();
        return "aborted";
    }

    private static string RegisterDispose(string id, HttpContext context)
    {
        context.Response.RegisterForDisposeAsync(new Held(id));
        return "registered";
    }

    private static async Task<string> SlowAsync(int milliseconds, string id, CancellationToken token)
    {
        Outcomes[id] = "running";
        try
        {
            await Task.Delay(milliseconds, token);
            Record(id, "completed");
        }
        catch (OperationCanceledException)
        {
            Record(id, "cancelled");
        }

        return $"done {id}";
    }

    private static void Record(string id, string outcome)
    {
        Outcomes[id] = outcome;
        Console.WriteLine($"probe: action {id} {outcome}");
    }
}

sealed class Gate
{
    private readonly TaskCompletionSource open = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int arrived;

    public Task ArriveAsync(CancellationToken token)
    {
        if (Interlocked.Increment(ref arrived) == 2)
        {
            open.SetResult();
        }

        return open.Task.WaitAsync(token);
    }
}

static class Disposals
{
    private static readonly ConcurrentDictionary<string, bool> Gone = new(StringComparer.Ordinal);

    public static void Add(string id) => Gone[id] = true;

    public static bool Seen(string id) => Gone.ContainsKey(id);
}

// A scoped service of the host: one instance per service scope, and its disposal is seen.
sealed class ScopedProbe : IAsyncDisposable
{
    public string Id { get; } = Guid.NewGuid().ToString("N");

    public ValueTask DisposeAsync()
    {
        Disposals.Add(Id);
        return ValueTask.CompletedTask;
    }
}

sealed class Held(string id) : IAsyncDisposable
{
    public ValueTask DisposeAsync()
    {
        Disposals.Add(id);
        return ValueTask.CompletedTask;
    }
}

// MUTANT of the accessor: one field for the whole process, so one connection sees another's context.
sealed class StaticAccessor : IHttpContextAccessor
{
    private static HttpContext? current;

    public HttpContext? HttpContext
    {
        get => current;
        set => current = value;
    }
}
