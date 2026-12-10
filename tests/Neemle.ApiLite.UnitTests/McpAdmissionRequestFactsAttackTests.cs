// APIL-27 FULL round 2 (reviewer artifact A14)
using System;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.McpSecurityFixtures;
using static Neemle.ApiLite.Tests.McpSecurityHarness;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class McpAdmissionRequestFactsAttackTests
{
private static readonly Guid User =
Guid.Parse(
"11111111-1111-1111-1111-111111111111");

private static readonly Guid Tenant =
Guid.Parse(
"22222222-2222-2222-2222-222222222222");

private static readonly Guid Scope =
Guid.Parse(
"33333333-3333-3333-3333-333333333333");

private static object FactsOf(HttpContext context)
{
var typeName = ApiLiteBindings.Default.RequestFacts
.Replace(
"global::",
string.Empty,
StringComparison.Ordinal);

var type = typeof(McpHost).Assembly.GetType(
typeName,
throwOnError: true)!;

var method = type.GetMethod(
"Of",
BindingFlags.Public | BindingFlags.Static,
binder: null,
types: new[] { typeof(HttpContext) },
modifiers: null);

Assert.NotNull(method);

var facts = method!.Invoke(
null,
new object[] { context });

Assert.NotNull(facts);

return facts!;
}

private static Guid? Fact(
object facts,
string name)
{
var type = facts.GetType();

var property = type.GetProperty(name);

if (property is not null)
return (Guid?)property.GetValue(facts);

var field = type.GetField(name);

Assert.NotNull(field);

return (Guid?)field!.GetValue(facts);
}

[Theory]
[InlineData("tenant.perm", false)]
[InlineData("access.scope", true)]
[InlineData("scope.perm", true)]
public async Task Tenant_specific_admission_policy_cannot_be_bypassed(
string tool,
bool scopeBound)
{
Reset();

ScopeTenants[Scope] = Tenant;

Decide = (_, _, _) => true;

var ctx = new DefaultHttpContext();

Guid? observedTenant = null;
Guid? observedScope = null;

var stageCalls = 0;

StageAnswer = http =>
{
stageCalls++;

var facts = FactsOf(http);

observedTenant = Fact(facts, "TenantId");
observedScope = Fact(facts, "ScopeId");

// This policy blocks one particular tenant.
// Tenant-free operations are permitted.
return observedTenant != Tenant;
};

using var provider = new ServiceCollection()
.AddSingleton<IAuthorizer, Authorizer>()
.AddSingleton<DeclaredAccess>()
.AddSingleton<DeclaredAudit>()
.AddSingleton<IAdmissionStage, Stage>()
.AddSingleton<IHttpContextAccessor>(
new HttpContextAccessor
{
HttpContext = ctx
})
.BuildServiceProvider();

ctx.RequestServices = provider;

var arguments = scopeBound
? $$"""{"scopeId":"{{Scope}}"}"""
: $$"""{"tenantId":"{{Tenant}}"}""";

using var request = JsonDocument.Parse(
$$$"""
{
"jsonrpc": "2.0",
"id": 2,
"method": "tools/call",
"params": {
"name": "{{{tool}}}",
"arguments": {{{arguments}}}
}
}
""");

var host = Batch1DeclaredFixtures.DeclaredFactsFixture.Registration.Create(provider);

var wire = await host.AnswerAsync(
"tools/call",
request.RootElement,
"2",
new McpCaller(User.ToString()),
provider,
new ApiLiteOptions());

var answer = Read(wire);

Assert.Equal(1, stageCalls);

Assert.True(answer.IsError, answer.Wire);
Assert.Equal("Forbidden", answer.Text);
Assert.Equal("forbidden", answer.Kind);

Assert.Equal<Guid?>(Tenant, observedTenant);

if (scopeBound)
Assert.Equal<Guid?>(Scope, observedScope);

Assert.Equal(0, Ran);
Assert.Empty(Asked);
Assert.Empty(Denials);
}
}
