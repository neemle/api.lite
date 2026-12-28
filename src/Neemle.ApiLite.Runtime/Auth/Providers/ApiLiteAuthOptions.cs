namespace Neemle.ApiLite;

public sealed class ApiLiteAuthOptions
{
    public ApiLiteAuthOptions() => Surfaces = [Rest, Mcp, Grpc, Soap, WebSocket];

    public AuthSurfaceProviders Rest { get; } = new(AuthSurface.Rest);

    public AuthSurfaceProviders Mcp { get; } = new(AuthSurface.Mcp);

    public AuthSurfaceProviders Grpc { get; } = new(AuthSurface.Grpc);

    public AuthSurfaceProviders Soap { get; } = new(AuthSurface.Soap);

    public AuthSurfaceProviders WebSocket { get; } = new(AuthSurface.WebSocket);

    // Every surface, in the order the start-up checks report them.
    internal IReadOnlyList<AuthSurfaceProviders> Surfaces { get; }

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
        foreach (var surface in Surfaces) surface.EnsureOpen();
        foreach (var surface in Surfaces.Where(s => s.Surface != AuthSurface.Soap)) surface.Add(provider, options);
        return this;
    }

    // The legacy rule: while no surface is configured at all (not by Use, UseRegisteredAuthenticator or None) a host's
    // registered IAuthenticator serves every surface. As soon as one is configured no other inherits it.
    internal bool LegacyApplies => Surfaces.All(s => s.State == AuthSurfaceState.NeverConfigured);

    // Shows the host's authenticator as the provider "bearer" on every surface; no surface becomes configured.
    internal void SeedLegacy()
    {
        foreach (var surface in Surfaces) surface.AddLegacy();
    }

    // A value that names no surface throws: it must not be answered with another surface's providers.
    internal AuthSurfaceProviders On(AuthSurface surface) =>
        Surfaces.FirstOrDefault(s => s.Surface == surface)
        ?? throw new ArgumentOutOfRangeException(nameof(surface), surface, "Not an authentication surface.");
}
