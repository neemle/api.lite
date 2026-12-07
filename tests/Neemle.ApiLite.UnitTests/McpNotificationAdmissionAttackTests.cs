// APIL-27 FULL round 1 (reviewer artifact A04): reviewer-authored, protected regression guard; do not weaken or delete
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.McpSecurityFixtures;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class McpNotificationAdmissionAttackTests
{
[Theory]
[InlineData(StatusCodes.Status401Unauthorized)]
[InlineData(StatusCodes.Status403Forbidden)]
[InlineData(StatusCodes.Status429TooManyRequests)]
public async Task Notification_does_not_overwrite_admission_status(
int refusalStatus)
{
Reset();

using var services = new ServiceCollection()
.AddLogging()
.BuildServiceProvider();

var ctx = new DefaultHttpContext
{
RequestServices = services
};

using var requestBody = new MemoryStream(
Encoding.UTF8.GetBytes(
"""
{
"jsonrpc": "2.0",
"method": "tools/call",
"params": {
"name": "mixed.auth",
"arguments": {}
}
}
"""));

using var responseBody = new MemoryStream();

ctx.Request.Body = requestBody;
ctx.Response.Body = responseBody;

StageAnswer = http =>
{
http.Response.StatusCode = refusalStatus;
return false;
};

var stage = new Stage();

var result = await McpJsonRpc.ServeAsync(
ctx,
async (method, root, id) =>
{
if (!await stage.AdmitAsync(ctx))
{
return AdmissionRefusal.McpAnswer(ctx, id);
}

Reached("action");
return "{}";
});

Assert.Equal(refusalStatus, ctx.Response.StatusCode);

await result.ExecuteAsync(ctx);

Assert.Equal(new[] { "stage" }, Order);
Assert.Equal(refusalStatus, ctx.Response.StatusCode);
}
}
