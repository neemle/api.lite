// APIL-60 FULL round 1, exchange P4: reviewer test source placed (803.6 step 1), disposition PASSES; the row that
// is the same text twice is not placed. The theory of the different texts is cut in two (section 301, method
// length) over one assertion method: every row and the assertion are as placed.
#pragma warning disable xUnit2013, xUnit2000, xUnit1026 // mechanical: the analyzers refuse the assertion forms
using Xunit;
using static Neemle.ApiLite.Tests.GeneratedText;

namespace Neemle.ApiLite.Tests;

public sealed class GeneratedTextCompactContractTests
{
[Theory]
[InlineData(
"Call(first, second, third);",
"Call(\n first,\n second,\n third\n);")]

[InlineData(
"if (value is { }) { return value; }",
"if (value is { })\n{\n return value;\n}")]

[InlineData(
"Call(first, second);",
"Call(first,\r\n second);")]

[InlineData(
"Call(\"a b\", false);",
"Call(\n \"a b\",\n false\n);")]

[InlineData(
"new(\"fields\", \"object\", false",
"new(\n \"fields\",\n \"object\",\n false")]

public void Equivalent_layouts_have_equal_normal_forms(
string first,
string second)
{
Assert.Equal(
Compact(first),
Compact(second));
}

[Theory]

// String literal whitespace.
[InlineData(
"Call(\"ab\");",
"Call(\"a b\");")]

// Identifier boundaries.
[InlineData(
"return Value();",
"returnValue();")]

// Argument order.
[InlineData(
"Call(first, second);",
"Call(second, first);")]

// Boolean values.
[InlineData(
"Call(true);",
"Call(false);")]

// Required argument metadata.
[InlineData(
"new(\"fields\", \"object\", false)",
"new(\"fields\", \"object\", true)")]

// Property names.
[InlineData(
"Audit(value.TenantId);",
"Audit(value.ScopeId);")]

// Literal values.
[InlineData(
"Call(\"parcel\");",
"Call(\"page\");")]

public void Semantically_different_text_has_different_normal_forms(
string first,
string second)
{
AssertDifferent(first, second);
}

[Theory]

// Numeric values.
[InlineData(
"Call(10);",
"Call(100);")]

// Logical operators.
[InlineData(
"if (a && b) Return();",
"if (a || b) Return();")]

// Semantically significant parentheses.
[InlineData(
"var result = (a + b) * c;",
"var result = a + b * c;")]

// Negation.
[InlineData(
"if (!await Admit()) Return();",
"if (await Admit()) Return();")]

// Different validation text.
[InlineData(
"Call(\"id must be a UUID\");",
"Call(\"idmustbeaUUID\");")]

// Token/operator boundaries.
[InlineData(
"var result = a + +b;",
"var result = a++b;")]

public void Semantically_different_operators_and_values_have_different_normal_forms(
string first,
string second)
{
AssertDifferent(first, second);
}

private static void AssertDifferent(
string first,
string second)
{
Assert.NotEqual(
Compact(first),
Compact(second));
}

[Fact]
public void Normalization_preserves_escaped_json_content()
{
const string correct =
"""
Call("{\"type\":\"object\"}");
""";

const string wrong =
"""
Call("{\"type\":\"ob ject\"}");
""";

Assert.NotEqual(
Compact(correct),
Compact(wrong));
}

[Fact]
public void Normalization_preserves_nullable_directives()
{
const string enabled =
"""
#nullable enable
public sealed class Generated {}
""";

const string disabled =
"""
#nullable disable
public sealed class Generated {}
""";

Assert.NotEqual(
Compact(enabled),
Compact(disabled));
}

[Fact]
public void Normalization_preserves_preprocessor_behavior()
{
const string enabled =
"""
#if true
Call();
#endif
""";

const string disabled =
"""
#if false
Call();
#endif
""";

Assert.NotEqual(
Compact(enabled),
Compact(disabled));
}

[Fact]
public void Normalization_is_idempotent()
{
const string source =
"""
Call(
first,
"a b",
false);
""";

Assert.Equal(
Compact(source),
Compact(Compact(source)));
}

[Fact]
public void Escaped_schema_fragment_remains_searchable()
{
const string expected =
"""
\"additionalProperties\":{\"type\":\"string\"}
""";

const string generated =
"""
var schema = "{\"additionalProperties\":{\"type\":\"string\"}}";
""";

Assert.Contains(
Compact(expected),
Compact(generated),
System.StringComparison.Ordinal);
}
}
