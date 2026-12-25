using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite;

public sealed class PatAuthenticationProvider : IAuthenticationProvider, IPatCredentialProvider
{
    private readonly Func<string, CancellationToken, ValueTask<PatIdentity?>> lookup;
    private readonly PatOptions options;

    public PatAuthenticationProvider(
        Func<string, CancellationToken, ValueTask<PatIdentity?>> lookup, PatOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(lookup);
        this.lookup = lookup;
        this.options = options ?? new PatOptions();
        Descriptor = new AuthSchemeDescriptor(this.options.Name, SchemeOf(this.options));
    }

    public string Name => options.Name;

    public AuthSchemeDescriptor Descriptor { get; }

    public async Task<AuthResult> AuthenticateAsync(HttpContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var presented = PatCarrier.Read(context.Request, options);
        if (presented.Answer is not null)
        {
            return presented.Answer;
        }

        if (!PatTokenText.Within(presented.Token, options.MaxTokenLength))
        {
            return AuthResult.Failed();
        }

        return await LookupAsync(context, presented.Token, cancellationToken);
    }

    private static OpenApiSecuritySchemeObject SchemeOf(PatOptions options)
    {
        if (options.AllowQueryToken)
        {
            return OpenApiSecuritySchemeObject.ApiKey(AuthParameterLocation.Query, PatCarrier.QueryName);
        }

        return options.HeaderName is null
            ? OpenApiSecuritySchemeObject.Http("bearer", "PAT")
            : OpenApiSecuritySchemeObject.ApiKey(AuthParameterLocation.Header, options.HeaderName);
    }

    private static bool Expired(HttpContext context, PatIdentity identity) =>
        identity.ExpiresAt is { } at && at <= context.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow();

    private async Task<AuthResult> LookupAsync(HttpContext context, string token, CancellationToken cancellationToken)
    {
        try
        {
            var identity = await lookup(token, cancellationToken);
            return identity is null || identity.TokenId == token || Expired(context, identity)
                ? AuthResult.Failed()
                : AuthResult.Authenticated(PrincipalOf(identity));
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return AuthResult.Failed();
        }
    }

    private AuthPrincipal PrincipalOf(PatIdentity identity) =>
        new(identity.Subject, Name, CredentialKind.Pat) { CredentialId = identity.TokenId, Scopes = identity.Scopes };
}
