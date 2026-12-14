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

    // The legacy rule: while no surface is configured at all (not by Use, UseRegisteredAuthenticator or None) a host's
    // registered IAuthenticator serves both. As soon as one is configured the other does not inherit it.
    internal bool LegacyApplies => Rest.State == AuthSurfaceState.NeverConfigured && Mcp.State == AuthSurfaceState.NeverConfigured;

    // Shows the host's authenticator as the provider "bearer" on both surfaces; neither surface becomes configured.
    internal void SeedLegacy()
    {
        Rest.AddLegacy();
        Mcp.AddLegacy();
    }

    internal AuthSurfaceProviders On(AuthSurface surface) => surface == AuthSurface.Rest ? Rest : Mcp;
}
