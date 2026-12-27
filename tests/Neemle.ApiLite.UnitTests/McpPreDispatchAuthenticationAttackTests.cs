// APIL-27 FULL round 1 (reviewer artifact A02): reviewer-authored, protected regression guard; do not weaken or delete
using Xunit;
using static Neemle.ApiLite.Tests.McpSecurityFixtures;
using static Neemle.ApiLite.Tests.McpSecurityHarness;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class McpPreDispatchAuthenticationAttackTests
{
[Theory]
[InlineData("{}")]
[InlineData("{\"tenantId\":123}")]
[InlineData("{\"unknownArgument\":true}")]
[InlineData(
"{\"tenantId\":\"22222222-2222-2222-2222-222222222222\","
+ "\"unexpected\":true}")]
public void Anonymous_private_calls_are_refused_before_shape_validation(
string arguments)
{
Reset();

var answer = CallOn(
DeclaredFixture,
"tenant.perm",
arguments,
caller: null);

Assert.True(answer.IsError, answer.Wire);
Assert.Equal("Unauthorized", answer.Text);
Assert.Equal("forbidden", answer.Kind);

Assert.Empty(Order);
Assert.Empty(Access);
Assert.Empty(Asked);
// The one record is the library's own refusal, handed to the declared audit: no actor, no entity, nothing read from
// the arguments (APIL-137).
Assert.Equal(
new PermissionDenialAudit(Guid.Empty, Guid.Empty, null, "mcp.tool", Guid.Empty, "tenant.perm"),
Assert.Single(Denials));
Assert.Equal(0, Ran);
}
}
