// APIL-27 FULL round 1 (reviewer artifact A06): reviewer-authored, protected regression guard; do not weaken or delete
using System;
using Microsoft.CodeAnalysis;
using Xunit;
using static Neemle.ApiLite.Tests.McpSecurityHarness;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class McpConflictingRoleAttackTests
{
private const string Source = """
[Authorize]
public class ConflictingRoleTools
{
[RequireTenantOwner]
[RequireTenantMember]
[McpTenancy(
McpTenancyClass.Bound,
TenantArg = "tenantId")]
[McpTool(
"conflict.roles",
Description = "conflicting role requirements",
Mask = "masked",
View = typeof(ThingView),
Serialized = typeof(SecJson))]
public Task<Outcome<Thing>> Conflict(Guid tenantId)
=> Act.Run();
}
""";

[Fact]
public void Conflicting_role_attributes_are_compile_time_errors()
{
var control = Compile(
Variant(
Source.Replace(
"[RequireTenantMember]",
string.Empty,
StringComparison.Ordinal)));

Assert.DoesNotContain(
control.Diagnostics,
diagnostic => diagnostic.Severity
== DiagnosticSeverity.Error);

var conflicting = Compile(Variant(Source));

Assert.Contains(
conflicting.Diagnostics,
diagnostic => diagnostic.Severity
== DiagnosticSeverity.Error);
}
}
