using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite;

// What a generated MCP tool calls for a [CurrentPat] parameter of a host type: the application's mapper, asked only for
// a caller authenticated by a personal access token. The library compares nothing of the mapping and catches nothing:
// what the token object holds, and what a throwing mapper means, are the application's.
public static class PatBinding
{
    public static TPat? From<TPat>(McpCaller caller, IServiceProvider services)
        where TPat : class =>
        caller.Principal is { CredentialKind: CredentialKind.Pat } principal
            ? services.GetService<IPatMapper<TPat>>()?.From(principal)?.Pat
            : null;
}
