using Microsoft.AspNetCore.Routing;

namespace Neemle.ApiLite;

// What MapApiLite hands a protocol's Map. Endpoints is the response-header surface REST, OpenAPI and MCP are mapped
// through, so the configured headers are on the protocol's answers too. Authentication holds the providers of every
// surface, the provider timeout and the legacy rule, as they stand once the start-up checks have passed.
public sealed record ProtocolMapping(
    IEndpointRouteBuilder Endpoints, ApiLiteOptions Options, ApiLiteAuthOptions Authentication);
