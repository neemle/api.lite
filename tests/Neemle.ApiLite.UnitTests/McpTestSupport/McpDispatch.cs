using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

internal static class McpDispatch
{
    internal static string Request(string method, string? parameters, string id = "1")
    {
        var tail = parameters is null ? "" : ",\"params\":" + parameters;
        return $"{{\"jsonrpc\":\"2.0\",\"id\":{id},\"method\":\"{method}\"{tail}}}";
    }

    internal static async Task<IResult> HandleAsync(DefaultHttpContext context, string request, string? user)
    {
        using var document = JsonDocument.Parse(request);
        var root = document.RootElement;
        var method = root.GetProperty("method").GetString()!;
        var methods = context.RequestServices.GetRequiredService<McpModernMethodTable>();
        Assert.True(methods.TryGet(method, out var handler), method);
        return await handler(new McpModernCall(
            context, method, root.GetProperty("id").GetRawText(), root, new McpCaller(user)));
    }

    internal static async Task<(int Status, string Body)> CallAsync(
        DefaultHttpContext context, string request, string? user)
    {
        if (context.Response.Body is not MemoryStream) context.Response.Body = new MemoryStream();
        await (await HandleAsync(context, request, user)).ExecuteAsync(context);
        var written = (MemoryStream)context.Response.Body;
        return (context.Response.StatusCode, Encoding.UTF8.GetString(written.ToArray()));
    }
}
