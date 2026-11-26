// What this file shows
//   Who the caller is, decided by the application. The generated code asks IAuthenticator for the caller of every
//   [Authorize] action (and of every MCP call), and answers 401 when it returns null. The library ships no
//   authenticator on purpose: a default would let everyone in, so an application that declares [Authorize] without
//   registering one is refused at start-up by MapApiLite, which names the missing service (chapter 6 of --check).
//
// This one accepts a single fixed bearer token and maps it to a fixed user id. A real application reads its own
// sessions or tokens here; the generated code only needs the user id back as a string.

using Neemle.ApiLite;

namespace ApiLiteDemo;

public sealed class DemoAuthenticator : IAuthenticator
{
    public const string Token = "demo-token";

    public static readonly Guid User = new("7d1f4c2a-0b9e-4e55-9a51-3c2f6b8d1e01");

    public string? Authenticate(HttpContext ctx) =>
        ctx.Request.Headers.Authorization.ToString() == "Bearer " + Token ? User.ToString() : null;
}
