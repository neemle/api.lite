// APIL-27 FULL round 1 (reviewer artifact A01): reviewer-authored, protected regression guard; do not weaken or delete
using System;
using Xunit;
using static Neemle.ApiLite.Tests.McpSecurityFixtures;
using static Neemle.ApiLite.Tests.McpSecurityHarness;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class McpEmptyScopeTenantAuditAttackTests
{
[Fact]
public void Invalid_scope_tenant_does_not_fabricate_a_permission_denial()
{
Reset();

var user = Guid.Parse(
"11111111-1111-1111-1111-111111111111");

var tenant = Guid.Parse(
"22222222-2222-2222-2222-222222222222");

var scope = Guid.Parse(
"33333333-3333-3333-3333-333333333333");

var item = Guid.Parse(
"44444444-4444-4444-4444-444444444444");

ScopeTenants[scope] = Guid.Empty;

Decide = (_, _, _) => true;

var arguments = $$"""
{
"tenantId": "{{tenant}}",
"scopeId": "{{scope}}",
"itemId": "{{item}}"
}
""";

var answer = CallOn(
DeclaredFixture,
"scope.audit",
arguments,
user.ToString());

Assert.True(answer.IsError, answer.Wire);
Assert.Equal("Forbidden", answer.Text);
Assert.Equal("forbidden", answer.Kind);

Assert.Equal(0, Ran);
Assert.Empty(Asked);
// No permission was asked, so none is filed as denied: the one record is the library's own refusal (APIL-137).
Assert.Equal(
new PermissionDenialAudit(user, Guid.Empty, null, "mcp.tool", Guid.Empty, "scope.audit"),
Assert.Single(Denials));
}
}
