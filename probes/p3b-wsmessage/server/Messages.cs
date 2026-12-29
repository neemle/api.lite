// APIL-228 (probe, never merge): the shape under test, D6 second half. "A new HttpContext over the connection's features,
// with its own Items, its own service scope, its own response object and an abort token linked to the connection."
// What D6 does not name is inherited from the connection, User included. The accessor points at the message context
// during the call.
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.Features.Authentication;

enum Calls
{
    // D6 as written.
    Own,

    // MUTANT: every call gets the connection's HttpContext, which D6 forbids.
    Shared,

    // MUTANT: the accessor is set and restored in the connection's own execution flow.
    Restore,

    // MUTANT: the abort token of the message is not linked to the connection.
    Unlinked,

    // MUTANT: D6 without its own response object; the message keeps the connection's.
    SharedResponse,

    // MUTANT: the accessor is left pointing at the message context after the call.
    Uncleared,

    // Observed only: D6 with an empty User of its own.
    OwnUser,

    // Observed only: D6 with an empty User of its own, then the default ASP.NET scheme authenticates each message.
    Reauthenticated,
}

static class Messages
{
    public static Task<string> CallAsync(HttpContext connection, Endpoint operation, Calls calls, string message,
        string after, CancellationToken gone)
    {
        var words = message.Split(' ');
        return calls switch
        {
            Calls.Shared => InvokeAsync(connection, operation, words, after),
            Calls.Restore => InNewContextAsync(connection, operation, calls, words, after, gone),
            _ => InOwnFlowAsync(connection, operation, calls, words, after, gone),
        };
    }

    // HttpContextAccessor keeps a holder that every flow of the request shares, and setting it empties that holder. A
    // flow that does not carry the holder leaves the connection's as it was.
    private static async Task<string> InOwnFlowAsync(HttpContext connection, Endpoint operation, Calls calls,
        string[] words, string after, CancellationToken gone)
    {
        Task<string> call;
        using (ExecutionContext.SuppressFlow())
        {
            call = Task.Run(() => InNewContextAsync(connection, operation, calls, words, after, gone));
        }

        return await call;
    }

    private static async Task<string> InNewContextAsync(HttpContext connection, Endpoint operation, Calls calls,
        string[] words, string after, CancellationToken gone)
    {
        using var abort = calls == Calls.Unlinked
            ? new CancellationTokenSource()
            : CancellationTokenSource.CreateLinkedTokenSource(gone);
        await using var scope = connection.RequestServices.GetRequiredService<IServiceScopeFactory>().CreateAsyncScope();
        using var body = new MemoryStream();
        var response = new MessageResponse();
        var message = NewContext(connection, scope.ServiceProvider, abort);
        if (calls != Calls.SharedResponse)
        {
            message.Features.Set<IHttpResponseFeature>(response);
            message.Features.Set<IHttpResponseBodyFeature>(new StreamResponseBodyFeature(body));
        }

        if (calls is Calls.OwnUser or Calls.Reauthenticated)
        {
            message.Features.Set<IHttpAuthenticationFeature>(new HttpAuthenticationFeature());
            message.Features.Set<IAuthenticateResultFeature>(new NoAuthenticateResult());
        }

        var accessor = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
        var before = accessor.HttpContext;
        accessor.HttpContext = message;
        try
        {
            if (calls == Calls.Reauthenticated)
            {
                await AuthenticateAsync(message);
            }

            var reply = await InvokeAsync(message, operation, words, after);
            if (abort.IsCancellationRequested && !gone.IsCancellationRequested)
            {
                return "refused Aborted";
            }

            // The operation answers "features" only to a caller the chain accepted; the list is made here.
            if (reply == "features")
            {
                return Describe(connection, message);
            }

            if (calls != Calls.SharedResponse)
            {
                await message.Response.CompleteAsync();
            }

            // D7: what a call wrote to the message's Response is not sent; the client gets an error answer. A call that
            // threw stays Internal, so a write that failed is not reported as a write that was held.
            return reply != "refused Internal"
                && (body.Length > 0 || message.Response.StatusCode != StatusCodes.Status200OK)
                    ? $"refused StageAnswered status={message.Response.StatusCode} bytes={body.Length}"
                    : reply;
        }
        finally
        {
            try
            {
                await response.RunCompletedAsync();
            }
            finally
            {
                if (calls != Calls.Uncleared)
                {
                    accessor.HttpContext = before;
                }
            }
        }
    }

    private static DefaultHttpContext NewContext(HttpContext connection, IServiceProvider services,
        CancellationTokenSource abort)
    {
        var features = new FeatureCollection(connection.Features);
        features.Set<IItemsFeature>(new ItemsFeature());
        features.Set<IServiceProvidersFeature>(new MessageServices { RequestServices = services });
        features.Set<IHttpRequestLifetimeFeature>(new MessageLifetime(abort));

        // SetEndpoint writes into the feature it finds, so an inherited one would be the connection's.
        features.Set<IEndpointFeature>(new MessageEndpoint());
        return new DefaultHttpContext(features);
    }

    // What UseAuthentication does for a request.
    private static async Task AuthenticateAsync(HttpContext message)
    {
        var schemes = message.RequestServices.GetRequiredService<IAuthenticationSchemeProvider>();
        if (await schemes.GetDefaultAuthenticateSchemeAsync() is { } scheme
            && (await message.AuthenticateAsync(scheme.Name)).Principal is { } principal)
        {
            message.User = principal;
        }
    }

    private static async Task<string> InvokeAsync(HttpContext context, Endpoint operation, string[] words, string after)
    {
        context.SetEndpoint(operation);
        context.Items[Operation.Words] = words;
        context.Items[Operation.After] = after;
        context.Items.Remove(Operation.Reply);
        try
        {
            await operation.RequestDelegate!(context);
            return context.Items[Operation.Reply] as string ?? "refused Internal";
        }
#pragma warning disable CA1031 // D1: an unexpected exception is logged and answered with a constant text.
        catch (Exception error)
#pragma warning restore CA1031
        {
            Console.WriteLine($"probe: call failed: {error.GetType().Name}: {error.Message}");
            return "refused Internal";
        }
    }

    // Which feature objects of the message context are the connection's own.
    private static string Describe(HttpContext connection, HttpContext message)
    {
        var shared = new List<string>();
        var own = new List<string>();
        foreach (var feature in connection.Features)
        {
            (ReferenceEquals(message.Features[feature.Key], feature.Value) ? shared : own).Add(feature.Key.Name);
        }

        shared.Sort(StringComparer.Ordinal);
        own.Sort(StringComparer.Ordinal);
        return $"own: {string.Join(' ', own)}; the connection's: {string.Join(' ', shared)}";
    }
}

// The response object of one message. The base class drops what is registered for completion, so a disposable handed to
// the Response would never be disposed.
sealed class MessageResponse : HttpResponseFeature
{
    private readonly Stack<(Func<object, Task> Run, object State)> completed = new();

    public override void OnCompleted(Func<object, Task> callback, object state) => completed.Push((callback, state));

    public async Task RunCompletedAsync()
    {
        while (completed.TryPop(out var next))
        {
            try
            {
                await next.Run(next.State);
            }
#pragma warning disable CA1031 // The next callback still runs; the failure is logged.
            catch (Exception error)
#pragma warning restore CA1031
            {
                Console.WriteLine($"probe: a completion callback failed: {error.GetType().Name}: {error.Message}");
            }
        }
    }
}

sealed class MessageServices : IServiceProvidersFeature
{
    public required IServiceProvider RequestServices { get; set; }
}

sealed class MessageLifetime(CancellationTokenSource abort) : IHttpRequestLifetimeFeature
{
    public CancellationToken RequestAborted { get; set; } = abort.Token;

    public void Abort() => abort.Cancel();
}

sealed class MessageEndpoint : IEndpointFeature
{
    public Endpoint? Endpoint { get; set; }
}

sealed class NoAuthenticateResult : IAuthenticateResultFeature
{
    public AuthenticateResult? AuthenticateResult { get; set; }
}
