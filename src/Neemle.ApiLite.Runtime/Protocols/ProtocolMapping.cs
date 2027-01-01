using Microsoft.AspNetCore.Routing;

namespace Neemle.ApiLite;

public sealed record ProtocolMapping(
    IEndpointRouteBuilder Endpoints, ApiLiteOptions Options, ApiLiteAuthOptions Authentication);
