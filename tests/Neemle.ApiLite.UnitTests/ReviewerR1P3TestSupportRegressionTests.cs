// APIL-60 FULL round 1, exchange P3: reviewer test source placed (803.6 step 1), admitted rows; layout only.
#pragma warning disable xUnit2013, xUnit2000, xUnit1026 // mechanical: the analyzers refuse the assertion forms
using System;
using System.Linq;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class P3TestSupportRegressionTests
{
private const string WireD = "global::Wire.D";

private const string WriterType =
"global::System.Text.Json.Utf8JsonWriter";

private static string Registration(
string type,
string writer = "W",
string reader = "R") =>
$"global::Neemle.JsonLite.JsonCodec<{type}>" +
$".Register({writer}, {reader});";

private static string WriterMethod(
string type,
string member,
string name = "W") =>
$"static void {name}({WriterType} w, {type} v)" +
$"{{ w.WritePropertyName(\"{member}\"); }}";

private static string Codec(
string registration,
string methods) =>
"class C\n{\n" +
" static void Register()\n {\n" +
registration +
"\n }\n" +
methods +
"\n}";
// M04: The method body starts after the parameter list,
// not at the first brace after the method name.
[Fact]
public void M04_ParameterAttributeIsNotTheMethodBody()
{
const string source = """
void M([A(new int[] { 1 })] int x)
{
Actual();
}
""";

var body = GeneratedText.Method(
source,
"M",
exact: true);

Assert.Equal(
new[] { "Actual", "(", ")", ";" },
body.Select(t => t.Text).ToArray());
}

// M05: Invalid or empty search snippets must not
// produce successful code assertions.
[Theory]
[InlineData("")]
[InlineData("/* comment */")]
[InlineData("\"unterminated")]
[InlineData("F(\"unterminated")]
public void M05_InvalidSnippetMustNotMatch(
string snippet)
{
var code = GeneratedText.Code(
"F(\"real\");");

bool matched;

try
{
matched = GeneratedText.Holds(
code,
snippet);
}
catch (ArgumentException)
{
// Explicit rejection is acceptable.
return;
}
catch (InvalidOperationException)
{
// Explicit rejection is acceptable.
return;
}

Assert.False(matched);
}

// M07: A member access ending in ".w" is not
// equivalent to the local parameter named "w".
[Theory]
[InlineData("other.w")]
[InlineData("this.w")]
public void M07_QualifiedReceiverIsNotTheWriterParameter(
string receiver)
{
var body = GeneratedText.Code(
$"{receiver}.WritePropertyName(\"Ghost\");");

var writer = new JsonLiteWriters.Writer(
"w",
body);

Assert.False(writer.Writes("Ghost"));
}

// M08: Source spelling and decoded string values
// are not interchangeable.
[Fact]
public void M08_EscapeSpellingIsNotThePropertyValue()
{
const string source = """
w.WritePropertyName("A\n");
""";

var writer = new JsonLiteWriters.Writer(
"w",
GeneratedText.Code(source));

// This is a literal backslash followed by n.
Assert.False(writer.Writes(@"A\n"));
}

[Fact]
public void M08_QuotedPropertyNameMustBeRecognized()
{
const string source = """
w.WritePropertyName("A\"B");
""";

var writer = new JsonLiteWriters.Writer(
"w",
GeneratedText.Code(source));

Assert.True(writer.Writes("A\"B"));
}

// M09: A numeric Word token is not a method name.
[Fact]
public void M09_NumericReaderIsNotAPlainName()
{
var source = Codec(
Registration(WireD, reader: "123"),
WriterMethod(WireD, "Ghost"));

var writer = JsonLiteWriters.Of(
source,
WireD);

Assert.True(writer.Empty);
}

// M10: Exact method names are insufficient when
// multiple overloads have the same name.
[Fact]
public void M10_WriterOverloadMustBeSelectedByType()
{
var source = Codec(
Registration(WireD),
WriterMethod("global::Wire.E", "OfE") +
"\n" +
WriterMethod(WireD, "OfD"));

var writer = JsonLiteWriters.Of(
source,
WireD);

Assert.False(writer.Empty);
Assert.Equal("w", writer.Parameter);
Assert.Equal(new[] { "OfD" }, writer.Names());
}

// m01: Generic method declarations also have bodies.
[Fact]
public void Minor01_GenericMethodBodyMustBeFound()
{
const string source = """
void M<T>()
{
Actual();
}
""";

var body = GeneratedText.Method(
source,
"M",
exact: true);

Assert.True(
GeneratedText.Holds(body, "Actual();"));
}

// m02: Whitespace between closing generic brackets
// does not change the registered generic type.
[Fact]
public void Minor02_GenericRegistrationMustIgnoreClosingBracketLayout()
{
const string type = "global::Wire.D<int>";

const string registration = """
global::Neemle.JsonLite.JsonCodec<
global::Wire.D<int> >.Register(W, R);
""";

var source = Codec(
registration,
WriterMethod(type, "Actual"));

var writer = JsonLiteWriters.Of(
source,
type);

Assert.False(writer.Empty);
Assert.Equal(
new[] { "Actual" },
writer.Names());
}

// m03: A declaration is not a call.
[Fact]
public void Minor03_LocalFunctionDeclarationIsNotAWriteCall()
{
const string source = """
void WritePropertyName(string name)
{
}

w.WritePropertyName("Actual");
""";

var names = JsonLiteWriters.Names(
GeneratedText.Code(source));

Assert.Equal(
new[] { "Actual" },
names);
}
}
