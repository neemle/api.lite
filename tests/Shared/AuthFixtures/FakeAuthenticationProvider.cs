using Microsoft.AspNetCore.Http;

namespace Neemle.ApiLite.Tests.AuthFixtures;

public sealed class FakeAuthenticationProvider : IAuthenticationProvider
{
    private readonly FakeAuthStep[] script;
    private readonly List<FakeAuthRequest> seen = [];
    private readonly object gate = new();
    private int calls;

    public FakeAuthenticationProvider(string name, params FakeAuthStep[] script)
    {
        Name = name;
        Descriptor = new AuthSchemeDescriptor("fake", OpenApiSecuritySchemeObject.Http("bearer"));
        this.script = script;
    }

    public string Name { get; }

    public AuthSchemeDescriptor Descriptor { get; }

    public int Calls => Volatile.Read(ref calls);

    public IReadOnlyList<FakeAuthRequest> Seen
    {
        get
        {
            lock (gate)
            {
                return [.. seen];
            }
        }
    }

    public Task<AuthResult> AuthenticateAsync(HttpContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var index = Interlocked.Increment(ref calls) - 1;
        lock (gate)
        {
            seen.Add(new FakeAuthRequest(
                context.Request.Method, context.Request.Path.Value ?? "", context.Request.Headers.Authorization.Count > 0));
        }

        var step = script.Length == 0 ? FakeAuthStep.Anonymous() : script[Math.Min(index, script.Length - 1)];
        return step.Run(context, cancellationToken);
    }

    public override string ToString() => $"FakeAuthenticationProvider {Name}: {Calls} call(s)";
}
