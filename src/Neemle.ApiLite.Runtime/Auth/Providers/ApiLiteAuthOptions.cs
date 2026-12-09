namespace Neemle.ApiLite;

public sealed class ApiLiteAuthOptions
{
    public ApiLiteAuthOptions()
    {
        Rest = new AuthSurfaceProviders(AuthSurface.Rest);
        Mcp = new AuthSurfaceProviders(AuthSurface.Mcp);
    }

    public AuthSurfaceProviders Rest { get; }

    public AuthSurfaceProviders Mcp { get; }

    public TimeSpan ProviderTimeout { get; set; } = TimeSpan.FromSeconds(5);

    public ApiLiteAuthOptions Use(IAuthenticationProvider provider) => Register(provider, new AuthProviderOptions());

    public ApiLiteAuthOptions Use(IAuthenticationProvider provider, Action<AuthProviderOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var options = new AuthProviderOptions();
        configure(options);
        return Register(provider, options);
    }

    private ApiLiteAuthOptions Register(IAuthenticationProvider provider, AuthProviderOptions options)
    {
        ArgumentNullException.ThrowIfNull(provider);
        Rest.EnsureOpen();
        Mcp.EnsureOpen();
        Rest.Add(provider, options);
        Mcp.Add(provider, options);
        return this;
    }

    internal AuthSurfaceProviders On(AuthSurface surface) => surface == AuthSurface.Rest ? Rest : Mcp;
}
