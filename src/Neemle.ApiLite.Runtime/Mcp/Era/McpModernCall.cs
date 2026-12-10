using System.Text.Json;
using Microsoft.AspNetCore.Http;

namespace Neemle.ApiLite;

// Root is valid only while the handler runs: the era router disposes the request document once it returns, so a handler
// reads it before its task completes and its IResult carries no JsonElement of it.
internal sealed record McpModernCall(HttpContext Http, string Method, string Id, JsonElement Root, McpCaller Caller);
