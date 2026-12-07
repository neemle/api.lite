// APIL-27 FULL round 2 (reviewer artifact A15)
using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.McpSecurityFixtures;
using static Neemle.ApiLite.Tests.McpSecurityHarness;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class McpMalformedNotificationMethodAttackTests
{
[Theory]
[InlineData("123")]
[InlineData("true")]
[InlineData("{}")]
[InlineData("[]")]
public async Task Malformed_method_returns_invalid_request(
string methodValue)
{
Reset();

using var provider = new ServiceCollection()
.AddLogging()
.AddSingleton<IAuthorizer, Authorizer>()
.AddSingleton<IPermissionDenialAudit, Audit>()
.AddSingleton<ITenantAccess, TenantAccessDouble>()
.AddSingleton<IAdmissionStage, Stage>()
.BuildServiceProvider();

var host = Fixture.Registration.Create(provider);

var ctx = new DefaultHttpContext
{
RequestServices = provider
};

var request = $$$"""
{
"jsonrpc": "2.0",
"method": {{{methodValue}}},
"params": {
"name": "mixed.auth",
"arguments": {}
}
}
""";

using var requestBody = new MemoryStream(
Encoding.UTF8.GetBytes(request));

using var responseBody = new MemoryStream();

ctx.Request.Body = requestBody;
ctx.Response.Body = responseBody;

var dispatches = 0;

var result = await McpJsonRpc.ServeAsync(
ctx,
(method, root, id) =>
{
dispatches++;

return host.AnswerAsync(
method,
root,
id,
new McpCaller(
"11111111-1111-1111-1111-111111111111"),
provider,
new ApiLiteOptions());
});

await result.ExecuteAsync(ctx);

var response = Encoding.UTF8.GetString(
responseBody.ToArray());

using var document = JsonDocument.Parse(response);

var root = document.RootElement;

Assert.Equal(
-32600,
root.GetProperty("error")
.GetProperty("code")
.GetInt32());

Assert.Equal(
JsonValueKind.Null,
root.GetProperty("id").ValueKind);

Assert.Equal(0, dispatches);
Assert.Equal(0, Ran);
Assert.Empty(Order);
Assert.Empty(Access);
Assert.Empty(Asked);
Assert.Empty(Denials);
}
}
