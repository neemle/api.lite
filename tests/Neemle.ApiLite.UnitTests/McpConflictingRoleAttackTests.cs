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
[SecOwner]
[SecMember]
[McpAccess(
McpAccessClass.Bound,
Model = "tenantId",
Arg = "tenantId")]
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
DeclaredVariant(
Source.Replace(
"[SecMember]",
string.Empty,
StringComparison.Ordinal)));

Assert.DoesNotContain(
control.Diagnostics,
diagnostic => diagnostic.Severity
== DiagnosticSeverity.Error);

var conflicting = Compile(DeclaredVariant(Source));

Assert.Contains(
conflicting.Diagnostics,
diagnostic => diagnostic.Severity
== DiagnosticSeverity.Error);

// APIL-198: the refusal is the one of the gate rule, by id, and it names the tool.
var refused = Assert.Single(
conflicting.Diagnostics,
diagnostic => diagnostic.Id == "APILITE021");
Assert.Equal(
DiagnosticSeverity.Error,
refused.Severity);
Assert.Contains(
"conflict.roles",
refused.GetMessage(),
StringComparison.Ordinal);
Assert.Contains(
"more than one gate attribute",
refused.GetMessage(),
StringComparison.Ordinal);
Assert.DoesNotContain(
control.Diagnostics,
diagnostic => diagnostic.Id == "APILITE021");
}
}
