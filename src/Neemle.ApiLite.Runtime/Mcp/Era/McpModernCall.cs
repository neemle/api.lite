using System.Text.Json;
using Microsoft.AspNetCore.Http;

namespace Neemle.ApiLite;

internal sealed record McpModernCall(HttpContext Http, string Method, string Id, JsonElement Root, McpCaller Caller);
