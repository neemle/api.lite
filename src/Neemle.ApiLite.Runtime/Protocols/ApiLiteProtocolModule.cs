namespace Neemle.ApiLite;

// What the module initializer of one protocol registers for one assembly. MapApiLite only calls what it is given, so a
// protocol no assembly uses is referenced by nothing and can be trimmed. A module whose Enabled answers false is not
// asked for anything else: it has no route, contract route or requirement, so nothing of it is checked. The providers a
// host configured on its surface are still checked, as on every surface.
public sealed class ApiLiteProtocolModule
{
    public required string Assembly { get; init; }

    // The surface whose providers check the callers of this protocol.
    public required AuthSurface Surface { get; init; }

    // Read from the host's options at start-up: the off switch of the protocol.
    public required Func<ApiLiteOptions, bool> Enabled { get; init; }

    // The paths this registration claims under the host's options. A path two registrations claim stops start-up.
    public required Func<ApiLiteOptions, IReadOnlyList<string>> Paths { get; init; }

    // Maps the routes of the protocol, the contract routes included.
    public required Action<ProtocolMapping> Map { get; init; }

    // What the marked actions need, checked at start-up as the requirements of a REST module are.
    public required IReadOnlyList<ApiLiteRequirement> Requires { get; init; }
}
