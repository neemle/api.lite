using Microsoft.AspNetCore.Http;

namespace Neemle.ApiLite.Tests;

// An authenticator that fails: a host whose identity provider is down must not turn the failure into an admission.
internal sealed class SecThrowingAuthenticator : IAuthenticator
{
    public int Asked { get; private set; }

    public string? Authenticate(HttpContext ctx)
    {
        Asked++;
        throw new InvalidOperationException("identity provider unavailable");
    }
}
