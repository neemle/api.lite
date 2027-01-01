using Microsoft.Extensions.Primitives;
using Neemle.ApiLite;
using Neemle.ApiLite.Generated;

namespace ApiLiteDemo;

internal static class QaRoutes
{
    public static void Map(WebApplication app) => app.MapGet("/qa/call/{name}", (RequestDelegate)Handle);

    private static async Task Handle(HttpContext ctx)
    {
        using var call = new CancellationTokenSource();
        if (ctx.Request.Query.ContainsKey("cancelled")) await call.CancelAsync();
        var request = new OperationRequest(new Dictionary<string, StringValues>(), null);
        QaScope.Drain();
        var result = (string)ctx.Request.RouteValues["name"]! switch
        {
            "plain" => await QaController_Plain_029f73be3ebb3434Call.CallAsync(ctx, request, call.Token),
            "made" => await QaController_Made_6f3ed212c57ae535Call.CallAsync(ctx, request, call.Token),
            "dup" => await QaController_Dup_e1dcc4bfbad4bd51Call.CallAsync(ctx, request, call.Token),
            "mine" => await QaController_Mine_b4682612ec9d13dbCall.CallAsync(ctx, request, call.Token),
            "missing" => await QaController_Missing_5fae7c3d800616c0Call.CallAsync(ctx, request, call.Token),
            "denied" => await QaController_Denied_152be1c5d4ae4033Call.CallAsync(ctx, request, call.Token),
            _ => await QaController_Token_a002d6e17f99de25Call.CallAsync(ctx, request, call.Token),
        };
        ctx.Response.Headers["X-Qa-Status"] = result.Status.ToString();
        ctx.Response.Headers["X-Qa-Scope"] = QaScope.Drain();
        if (result.Value is { } value) await ctx.Response.Body.WriteAsync(value);
        else await ctx.Response.WriteAsync(result.Text ?? "<null>");
    }
}
