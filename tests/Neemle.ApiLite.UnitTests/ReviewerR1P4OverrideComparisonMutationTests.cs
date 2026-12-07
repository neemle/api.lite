// APIL-60 FULL round 1, exchange P4: reviewer test source placed (803.6 step 1), disposition PASSES: Compact keeps the
// #nullable directive, so the comparison the reviewer proposed as passing is a difference. The pinned property is that
// difference: the closing comparison is the reviewer's with Assert.NotEqual for Assert.Equal.
#pragma warning disable xUnit2013, xUnit2000, xUnit1026 // mechanical: the analyzers refuse the assertion forms
using System;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class OverrideComparisonMutationTests
{
[Fact]
public void Edited_comparison_does_not_miss_an_unrelated_nullable_change()
{
const string defaultToken = "DefaultReader";
const string overrideToken = "CustomReader";

const string baseline =
"""
#nullable enable
public static class Generated
{
public static object Read() => DefaultReader.Read();
}
""";

const string changed =
"""
#nullable disable
public static class Generated
{
public static object Read() => CustomReader.Read();
}
""";

Assert.Contains(
defaultToken,
baseline,
StringComparison.Ordinal);

Assert.DoesNotContain(
defaultToken,
changed,
StringComparison.Ordinal);

var carried =
baseline.Split(
defaultToken,
StringSplitOptions.None).Length - 1;

Assert.True(carried > 0);

// Exactly the edited comparison, as the property: the unrelated change is not missed.
Assert.NotEqual(
GeneratedText.Compact(
baseline.Replace(
defaultToken,
overrideToken,
StringComparison.Ordinal)),
GeneratedText.Compact(changed));

// Establish that a non-layout difference exists.
Assert.NotEqual(
baseline.Replace(
defaultToken,
overrideToken,
StringComparison.Ordinal),
changed);
}
}
