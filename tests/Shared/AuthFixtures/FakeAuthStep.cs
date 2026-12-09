using Microsoft.AspNetCore.Http;

namespace Neemle.ApiLite.Tests.AuthFixtures;

public sealed class FakeAuthStep
{
    private readonly Func<CancellationToken, Task<AuthResult>> run;

    private FakeAuthStep(Func<CancellationToken, Task<AuthResult>> run) => this.run = run;

    internal Task<AuthResult> Run(HttpContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        return run(cancellationToken);
    }

    public static FakeAuthStep Anonymous() => Of(AuthResult.Anonymous());

    public static FakeAuthStep Authenticated(AuthPrincipal principal) => Of(AuthResult.Authenticated(principal));

    public static FakeAuthStep Challenge(AuthChallenge challenge) => Of(AuthResult.Challenge(challenge));

    public static FakeAuthStep Failed() => Of(AuthResult.Failed());

    public static FakeAuthStep Throw(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return new FakeAuthStep(_ => throw exception);
    }

    public static FakeAuthStep Fault(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return new FakeAuthStep(_ => Task.FromException<AuthResult>(exception));
    }

    public static FakeAuthStep Await(TaskCompletionSource<AuthResult> source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return new FakeAuthStep(async cancellationToken =>
        {
            using var registration = cancellationToken.Register(() => source.TrySetCanceled(cancellationToken));
            return await source.Task;
        });
    }

    private static FakeAuthStep Of(AuthResult result) => new(_ => Task.FromResult(result));
}
