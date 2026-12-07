// APIL-60 FULL round 1, exchange P4: reviewer test source placed (803.6 step 1), disposition PASSES: Compact detects
// every mutation of the rows, so the reviewer's closing assertion (Compact(expected) contained in Compact(mutated))
// fails on them. The property the rows pin is the opposite one, and the closing assertion of each test is its negation:
// the test stays green only while Compact keeps the difference. The rows whose two texts are the same string (two
// rows of the proposal) are not placed; they cannot differ by any code.
#pragma warning disable xUnit2013, xUnit2000, xUnit1026 // mechanical: the analyzers refuse the assertion forms
using System;
using Xunit;
using static Neemle.ApiLite.Tests.GeneratedText;

namespace Neemle.ApiLite.Tests;

public sealed class CompactMutationTests
{
[Theory]

// ArrayOfBodyShapeBinderTests
[InlineData(
"global::Neemle.ApiLite.McpArgs.TryShapeSet<global::FxExec.TreeNode>(__a, " +
"\"nodes\", __McpShape_FxExec_TreeNode, out var",
"global::Neemle.ApiLite.McpArgs.TryShapeSet<global::FxExec.TreeNode>(__a, " +
"\"no des\", __McpShape_FxExec_TreeNode, out var")]

[InlineData(
"__path + \".children\", __McpShape_FxExec_TreeNode, out var",
"__path + \".chil dren\", __McpShape_FxExec_TreeNode, out var")]

// McpStrictSetBinderTests
[InlineData(
"global::Neemle.ApiLite.McpArgs.TryShapeSet<global::StrictSetFixture.Tree>(__a, " +
"\"nodes\", __McpShape_StrictSetFixture_Tree, out var",
"global::Neemle.ApiLite.McpArgs.TryShapeSet<global::StrictSetFixture.Tree>(__a, " +
"\"no des\", __McpShape_StrictSetFixture_Tree, out var")]

[InlineData(
"__path + \".children\", __McpShape_StrictSetFixture_Tree, out var",
"__path + \".chil dren\", __McpShape_StrictSetFixture_Tree, out var")]

public void Compact_keeps_the_mutation_visible(
string expected,
string mutated)
{
AssertVisible(expected, mutated);
}

[Theory]

// EchoedMaskTests
[InlineData(
"__e.Message is \"no such entry here\" ? __e.Message",
"__e.Message is \"nosuchentryhere\" ? __e.Message")]

// ConfiguredArraySchemaTests
// McpMapShapedArgumentTests
[InlineData(
"new(\"fields\", \"object\", false",
"new(\"fie lds\", \"object\", false")]

// McpAdmissionStageEmissionTests
[InlineData(
"McpTenancyClass.Resolved, null, null, \"page\", ",
"McpTenancyClass.Resolved, null, null, \"pa ge\", ")]

// McpDeclaredRequiredArgumentTests
[InlineData(
"new(\"chapter\", \"string\", false, \"legacy alias of slug; slug wins when both are given\", false,",
"new(\"chapter\", \"string\", false, \"legacy alias of slug; slug wins when both aregiven\", false,")]

// McpGeneratedWritePathTests
[InlineData(
"Audit(__pat, __v.TenantId, __v.ScopeId, \"thing\", __v.Id, \"updated\")",
"Audit(__pat, __v.TenantId, __v.ScopeId, \"th ing\", __v.Id, \"updated\")")]

[InlineData(
"Audit(__pat, __v.TenantId, __v.ScopeId, \"thing\", __v.Id, \"updated\")",
"Audit(__pat, __v.TenantId, __v.ScopeId, \"thing\", __v.Id, \"up dated\")")]

// McpUnreachableMalformedLiteralTests
[InlineData(
"return global::Neemle.ApiLite.McpWire.ToolError(__id, \"id must be a UUID\"",
"return global::Neemle.ApiLite.McpWire.ToolError(__id, \"idmustbeaUUID\"")]

public void Compact_keeps_the_mutation_visible_in_the_literal_rows(
string expected,
string mutated)
{
AssertVisible(expected, mutated);
}

private static void AssertVisible(
string expected,
string mutated)
{
Assert.DoesNotContain(
expected,
mutated,
StringComparison.Ordinal);

// The pinned property: Compact keeps the mutation visible.
Assert.DoesNotContain(
Compact(expected),
Compact(mutated),
StringComparison.Ordinal);
}

[Fact]
public void Removing_token_boundaries_does_not_hide_an_invalid_return()
{
const string expected = "return SomeMethod();";

const string mutated = "returnSomeMethod();";

Assert.DoesNotContain(
expected,
mutated,
StringComparison.Ordinal);

Assert.DoesNotContain(
Compact(expected),
Compact(mutated),
StringComparison.Ordinal);
}
}
