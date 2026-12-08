using Microsoft.AspNetCore.Http;

namespace Neemle.ApiLite.Tests;

// An authenticator that takes the caller from the X-Test-User header, so one application, one service provider, serves
// several callers in turn and a test can look for state that leaks from one caller's request to the next.
internal sealed class SecHeaderAuthenticator : IAuthenticator
{
    internal const string Header = "X-Test-User";

    public string? Authenticate(HttpContext ctx) =>
        ctx.Request.Headers.TryGetValue(Header, out var user) && user.Count > 0 ? user[0] : null;
}
