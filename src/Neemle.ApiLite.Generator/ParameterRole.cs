namespace Neemle.ApiLite.Generator;

// What a parameter of a controller action is bound from, decided once for every generator that asks (ParameterRoles).
internal enum ParameterRole
{
    // [CurrentUser]: the id of the authenticated user, supplied and never sent.
    Current,

    // [CurrentPat]: the personal access token that authenticated the call, supplied and never sent.
    Pat,

    // The HttpContext of the request.
    Context,

    // The CancellationToken of the request: the framework supplies it, a caller never sends it.
    Token,

    // A token of the route.
    Route,

    // A scalar or a set read from the query string.
    Query,

    // Anything else: the JSON request body.
    Body,
}
