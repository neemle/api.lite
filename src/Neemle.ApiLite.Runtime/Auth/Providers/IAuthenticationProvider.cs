namespace Neemle.ApiLite;

public interface IAuthenticationProvider
{
    string Name { get; }

    AuthSchemeDescriptor Descriptor { get; }

    Task<AuthResult> AuthenticateAsync(Microsoft.AspNetCore.Http.HttpContext context, CancellationToken cancellationToken);
}
