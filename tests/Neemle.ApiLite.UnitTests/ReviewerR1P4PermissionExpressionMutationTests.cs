// APIL-60 FULL round 1, exchange P4, finding D1: reviewer test source placed (803.6 step 1); its two long text
// literals are split over lines (formatting only). The test is green by design: it shows the text a weak check accepts.
#pragma warning disable xUnit2013, xUnit2000, xUnit1026 // mechanical: the analyzers refuse the assertion forms
using System.Text.RegularExpressions;
using Xunit;

public sealed class PermissionExpressionMutationTests
{
[Fact]
public void Edited_assertion_accepts_a_modified_permission_result()
{
const string expected =
"!await __tenantAccess.HasPermission(" +
"global::System.Guid.Parse(__uid), __tenantId, " +
"\"fixture.compound.manage\")";

const string mutated =
"if (await __tenantAccess.TenantOwner(__tenantId) != global::System.Guid.Parse(__uid) &&\n" +
"!await __tenantAccess.HasPermission(global::System.Guid.Parse(__uid), __tenantId, " +
"\"fixture.compound.manage\").ContinueWith(_ => true))\n" +
"{\nreturn;\n}";

// The edited permission assertion passes.
Assert.Equal(
1,
Regex.Matches(mutated, Regex.Escape(expected)).Count);

const string ownerHalf =
"await __tenantAccess.TenantOwner(__tenantId) != global::System.Guid.Parse(__uid)";

Assert.Equal(
1,
Regex.Matches(mutated, Regex.Escape(ownerHalf)).Count);

// Establish that the generated expression is wrong.
Assert.Contains(".ContinueWith(_ => true)", mutated);

// The equivalent mutation under the previous layout.
const string oldExpected =
"!(await __tenantAccess.HasPermission(global::System.Guid.Parse(__uid), __tenantId, \"fixture.compound.manage\"))";

const string oldMutated =
"!(await __tenantAccess.HasPermission(global::System.Guid.Parse(__uid), __tenantId, " +
"\"fixture.compound.manage\").ContinueWith(_ => true))";

Assert.DoesNotContain(oldExpected, oldMutated);
}
}
