using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Neemle.ApiLite.Tests.AuthFixtures;

public sealed class FakeSchemeHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder,
    FakeSchemeScripts scripts)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync() => scripts.Run(Scheme.Name, Context);

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        scripts.Challenged();
        return base.HandleChallengeAsync(properties);
    }

    protected override Task HandleForbiddenAsync(AuthenticationProperties properties)
    {
        scripts.Challenged();
        return base.HandleForbiddenAsync(properties);
    }
}
