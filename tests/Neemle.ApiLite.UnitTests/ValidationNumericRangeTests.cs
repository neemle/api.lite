using System.Globalization;
using System.Numerics;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Neemle.ApiLite.Validation;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-95 (APIL-72 L08): [Minimum] and [Maximum], the first strict attribute pair. The member is compared in its own
// type, inclusive, and every row below is run on the validator the generator emitted, compiled and invoked. The matrix
// is the 803 LIGHT F7 one: the eleven number types, bounds at and next to the type's own limits, a bound beyond 2^53,
// a decimal bound, the (double) constructor, the nullable of each type, and NaN and the infinities.
[Trait("Layer", "Unit")]
public sealed class ValidationNumericRangeTests
{
    private static readonly string[] Integral = ["byte", "sbyte", "short", "ushort", "int", "uint", "long", "ulong"];

    private static readonly string[] Real = ["float", "double", "decimal"];

    // The range of an integral type.
    private static readonly Dictionary<string, (BigInteger Low, BigInteger High)> Range = new()
    {
        ["byte"] = (byte.MinValue, byte.MaxValue),
        ["sbyte"] = (sbyte.MinValue, sbyte.MaxValue),
        ["short"] = (short.MinValue, short.MaxValue),
        ["ushort"] = (ushort.MinValue, ushort.MaxValue),
        ["int"] = (int.MinValue, int.MaxValue),
        ["uint"] = (uint.MinValue, uint.MaxValue),
        ["long"] = (long.MinValue, long.MaxValue),
        ["ulong"] = (ulong.MinValue, ulong.MaxValue),
    };

    // One row: the member's type, the attribute as written, the value the member holds, and the answer (null: accepted).
    // Reported marks a whole-number bound outside the range of an integral member (APIL-97, L09): it is one APILITE042
    // Error at the attribute, and the rule is still written and still evaluates exactly (report-only).
    public sealed record Row(string Type, string Attribute, string Value, string? Answer, bool Reported = false)
    {
        public override string ToString() => $"{Type} [{Attribute}] = {Value} -> {Answer ?? "accepted"}";
    }

    private static string Literal(BigInteger value) => value == long.MinValue ? "long.MinValue" : value.ToString(CultureInfo.InvariantCulture);

    private static string Digits(BigInteger value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Make(string type, BigInteger value)
    {
        var (low, high) = Range[type];
        return value == low ? $"{type}.MinValue" : value == high ? $"{type}.MaxValue" : $"unchecked(({type}){Digits(value)})";
    }

    private static string Text(string kind, string bound) =>
        kind == "Minimum" ? $"V must be at least {bound}" : $"V must be at most {bound}";

    // Every integral type: bounds at and next to its limits (and across 2^53 and long.MaxValue for the two 64-bit types)
    // against the values at and next to its limits.
    private static IEnumerable<Row> IntegralRows()
    {
        foreach (var type in Integral)
        {
            var (low, high) = Range[type];
            var bounds = new SortedSet<BigInteger> { low - 1, low, low + 1, high - 1, high, high + 1 };
            var values = new SortedSet<BigInteger> { low, low + 1, high - 1, high };
            if (type is "long" or "ulong")
            {
                foreach (var edge in new BigInteger[] { 9007199254740993, long.MaxValue - 1, long.MaxValue })
                    bounds.Add(edge);
                foreach (var edge in new BigInteger[] { 9007199254740992, 9007199254740993, 9007199254740994, long.MaxValue - 1, long.MaxValue })
                    values.Add(edge);
                values.Add(long.MaxValue + (BigInteger)1);
            }

            // A bound the (long) constructor cannot write is not a row (a ulong above long.MaxValue binds to the (double)
            // one, which is a stated limit); a value outside the type is not one either.
            foreach (var bound in bounds.Where(b => b >= long.MinValue && b <= long.MaxValue))
                foreach (var value in values.Where(v => v >= low && v <= high))
                {
                    var reported = bound < low || bound > high;
                    yield return new Row(type, $"Minimum({Literal(bound)})", Make(type, value),
                        value < bound ? Text("Minimum", Digits(bound)) : null, reported);
                    yield return new Row(type, $"Maximum({Literal(bound)})", Make(type, value),
                        value > bound ? Text("Maximum", Digits(bound)) : null, reported);
                }
        }
    }

    private static string Suffix(string type) => type switch { "float" => "f", "decimal" => "m", _ => "" };

    private static string Value(string type, string number) => number + Suffix(type);

    // float, double and decimal against a bound written with the (double) constructor (a text with a point) and with the
    // (long) one (a whole number): the value one step below, on and above the bound.
    private static IEnumerable<Row> RealRows()
    {
        foreach (var type in Real)
        {
            // (bound as written, text in the message, value below, value above)
            foreach (var (bound, shown, below, above) in new[]
            {
                ("1.5", "1.5", "1.4", "1.6"),
                ("-1", "-1", "-2", "0"),
                ("0.1", "0.1", "0.09", "0.11"),
                ("0.3", "0.3", "0.29", "0.31"),
                ("1E-05", "1E-05", "0.000009", "0.000011"),
                ("1E+20", "1E+20", "99999999999999990000", "100000000000000010000"),
            })
            {
                // float cannot tell 99999999999999990000 from 1E+20, nor can double a small step of it: they get the
                // rows the type can hold.
                if (type != "decimal" && bound is "1E+20") continue;
                var on = bound.Replace("E+20", "00000000000000000000");
                yield return new Row(type, $"Minimum({bound})", Value(type, below), Text("Minimum", shown));
                yield return new Row(type, $"Minimum({bound})", Value(type, above), null);
                yield return new Row(type, $"Maximum({bound})", Value(type, below), null);
                yield return new Row(type, $"Maximum({bound})", Value(type, above), Text("Maximum", shown));
                // A float is the double of its own digits: 0.1f is not the double 0.1, so only a bound a float holds
                // has a value that is exactly the bound.
                if (type == "float" && bound is not ("1.5" or "-1")) continue;
                yield return new Row(type, $"Minimum({bound})", Value(type, on), null);
                yield return new Row(type, $"Maximum({bound})", Value(type, on), null);
            }
        }

        // A decimal bound that needs 16 and 17 digits is read through its shortest round-trip text, not through the cast
        // of the double (which keeps 15): the value that is the bound is accepted, and the one a digit below is refused.
        foreach (var (bound, on, below, above) in new[]
        {
            ("0.1234567890123456", "0.1234567890123456m", "0.1234567890123455m", "0.1234567890123457m"),
            ("0.12345678901234568", "0.12345678901234568m", "0.12345678901234567m", "0.12345678901234569m"),
        })
        {
            yield return new Row("decimal", $"Minimum({bound})", on, null);
            yield return new Row("decimal", $"Minimum({bound})", below, Text("Minimum", bound));
            yield return new Row("decimal", $"Maximum({bound})", on, null);
            yield return new Row("decimal", $"Maximum({bound})", above, Text("Maximum", bound));
        }

        // A bound decimal holds in the digits of its shortest text is compared in decimal, whatever a cast of the decimal
        // back to a double says (APIL-95 round 3 F3): the value that is the bound is accepted, and the one a digit
        // below it is refused with the text of the bound.
        yield return new Row("decimal", "Minimum(100.00000000000001)", "100.00000000000001m", null);
        yield return new Row("decimal", "Minimum(100.00000000000001)", "100.00000000000000m", Text("Minimum", "100.00000000000001"));
        yield return new Row("decimal", "Maximum(97065999.96313791)", "97065999.96313791m", null);
        yield return new Row("decimal", "Maximum(97065999.96313791)", "97065999.96313792m", Text("Maximum", "97065999.96313791"));
        yield return new Row("decimal", "Maximum(1E-28)", "0.0000000000000000000000000001m", null);
        yield return new Row("decimal", "Maximum(1E-28)", "0.0000000000000000000000000002m", Text("Maximum", "1E-28"));
        yield return new Row("int", "Minimum(123.45678901234567)", "123", Text("Minimum", "123.45678901234567"));
        yield return new Row("int", "Minimum(123.45678901234567)", "124", null);
        yield return new Row(
            "long", "Minimum(7.313342809416E+19)", "long.MaxValue", Text("Minimum", "73133428094160003072"), true);

        // The limits of the three types.
        yield return new Row("float", "Minimum(float.MinValue)", "float.MinValue", null);
        yield return new Row("float", "Maximum(float.MaxValue)", "float.MaxValue", null);
        yield return new Row("double", "Minimum(double.MinValue)", "double.MinValue", null);
        yield return new Row("double", "Maximum(double.MaxValue)", "double.MaxValue", null);
        yield return new Row("decimal", "Maximum(long.MaxValue)", "9223372036854775807m", null);
        yield return new Row("decimal", "Maximum(long.MaxValue)", "9223372036854775808m", Text("Maximum", "9223372036854775807"));
        yield return new Row("decimal", "Minimum(long.MinValue)", "-9223372036854775808m", null);
        yield return new Row("decimal", "Minimum(long.MinValue)", "-9223372036854775809m", Text("Minimum", "-9223372036854775808"));

        // A float compares with the bound rounded to float: 1.1f is the bound, though above the double 1.1.
        yield return new Row("float", "Minimum(1.1)", "1.1f", null);
        yield return new Row("float", "Maximum(1.1)", "1.1f", null);

        // The (double) constructor on an integral member: exact, in decimal.
        yield return new Row("int", "Minimum(1.5)", "1", Text("Minimum", "1.5"));
        yield return new Row("int", "Minimum(1.5)", "2", null);
        yield return new Row("int", "Maximum(1.5)", "1", null);
        yield return new Row("int", "Maximum(1.5)", "2", Text("Maximum", "1.5"));
        yield return new Row("long", "Minimum(9.223372036854775E+18)", "long.MaxValue", null);
        yield return new Row(
            "long", "Maximum(9.223372036854775E+18)", "long.MaxValue", Text("Maximum", "9223372036854774784"));
        yield return new Row("ulong", "Maximum(1.8446744073709552E+19)", "ulong.MaxValue", null, true);
        yield return new Row("byte", "Minimum(-0.5)", "0", null);
        yield return new Row("byte", "Maximum(-0.5)", "0", Text("Maximum", "-0.5"));

        // A bound written as a (long) on float and double is the double of it, shown with its exact digits.
        yield return new Row("double", "Minimum(9007199254740993)", "9007199254740992D", null);
        yield return new Row("double", "Minimum(9007199254740993)", "9007199254740990D", Text("Minimum", "9007199254740993"));
        yield return new Row("float", "Maximum(long.MaxValue)", "float.MaxValue", Text("Maximum", "9223372036854775807"));

        // NaN and the infinities are refused by each rule, whatever the bound.
        foreach (var type in new[] { "float", "double" })
            foreach (var bad in new[] { "NaN", "PositiveInfinity", "NegativeInfinity" })
            {
                yield return new Row(type, "Minimum(0)", $"{type}.{bad}", Text("Minimum", "0"));
                yield return new Row(type, "Maximum(0)", $"{type}.{bad}", Text("Maximum", "0"));
                yield return new Row(type, "Minimum(-1.5)", $"{type}.{bad}", Text("Minimum", "-1.5"));
                yield return new Row(type, "Maximum(1.5)", $"{type}.{bad}", Text("Maximum", "1.5"));
            }
    }

    // The nullable of every type: null passes, a value in range passes, a value out of it is refused.
    private static IEnumerable<Row> NullableRows()
    {
        foreach (var type in Integral.Concat(Real))
        {
            var four = type is "float" or "double" or "decimal" ? Value(type, "4") : $"({type})4";
            var five = type is "float" or "double" or "decimal" ? Value(type, "5") : $"({type})5";
            var six = type is "float" or "double" or "decimal" ? Value(type, "6") : $"({type})6";
            yield return new Row(type + "?", "Minimum(5)", "null", null);
            yield return new Row(type + "?", "Minimum(5)", four, Text("Minimum", "5"));
            yield return new Row(type + "?", "Minimum(5)", five, null);
            yield return new Row(type + "?", "Maximum(5)", "null", null);
            yield return new Row(type + "?", "Maximum(5)", six, Text("Maximum", "5"));
            yield return new Row(type + "?", "Maximum(5)", five, null);
        }

        foreach (var type in new[] { "float?", "double?" })
            foreach (var bad in new[] { "NaN", "PositiveInfinity", "NegativeInfinity" })
            {
                yield return new Row(type, "Minimum(0)", $"{type[..^1]}.{bad}", Text("Minimum", "0"));
                yield return new Row(type, "Maximum(0)", $"{type[..^1]}.{bad}", Text("Maximum", "0"));
            }

        // [Required] still refuses the null that a bound lets pass.
        yield return new Row("int?", "Required, Minimum(5)", "null", "V is required");
        yield return new Row("int?", "Required, Maximum(5)", "null", "V is required");
        yield return new Row("int?", "Required, Minimum(5)", "(int?)4", Text("Minimum", "5"));

        yield return new Row("ulong?", "Minimum(-1)", "null", null, true);
        yield return new Row("ulong?", "Minimum(-1)", "0UL", null, true);
        yield return new Row("ulong?", "Maximum(-1)", "null", null, true);
        yield return new Row("ulong?", "Maximum(-1)", "0UL", Text("Maximum", "-1"), true);
        yield return new Row("long?", "Minimum(long.MaxValue)", "long.MaxValue - 1", Text("Minimum", "9223372036854775807"));
    }

    // Optional<T> and Clearable<T>: absent / Unchanged and null / Cleared skip, a present value is checked.
    private static IEnumerable<Row> WrapperRows()
    {
        yield return new Row("Optional<int>", "Minimum(5)", "Optional<int>.Absent", null);
        yield return new Row("Optional<int>", "Minimum(5)", "Optional<int>.Of(4)", Text("Minimum", "5"));
        yield return new Row("Optional<int>", "Minimum(5)", "Optional<int>.Of(5)", null);
        yield return new Row("Optional<int>", "Maximum(5)", "Optional<int>.Absent", null);
        yield return new Row("Optional<int>", "Maximum(5)", "Optional<int>.Of(6)", Text("Maximum", "5"));
        yield return new Row("Optional<int>", "Maximum(5)", "Optional<int>.Of(5)", null);
        yield return new Row("Optional<int?>", "Minimum(5)", "Optional<int?>.Absent", null);
        yield return new Row("Optional<int?>", "Minimum(5)", "Optional<int?>.Of(null)", null);
        yield return new Row("Optional<int?>", "Minimum(5)", "Optional<int?>.Of(4)", Text("Minimum", "5"));
        yield return new Row("Optional<int?>", "Maximum(5)", "Optional<int?>.Of(null)", null);
        yield return new Row("Optional<int?>", "Maximum(5)", "Optional<int?>.Of(6)", Text("Maximum", "5"));
        yield return new Row("Optional<double>", "Minimum(0)", "Optional<double>.Of(double.NaN)", Text("Minimum", "0"));
        yield return new Row("Optional<double>", "Minimum(0)", "Optional<double>.Absent", null);
        yield return new Row("Optional<double?>", "Maximum(0)", "Optional<double?>.Of(double.PositiveInfinity)", Text("Maximum", "0"));
        yield return new Row("Optional<double?>", "Maximum(0)", "Optional<double?>.Of(null)", null);
        yield return new Row("Optional<decimal>", "Minimum(0.1)", "Optional<decimal>.Of(0.09m)", Text("Minimum", "0.1"));
        yield return new Row("Optional<ulong>", "Maximum(-1)", "Optional<ulong>.Of(0UL)", Text("Maximum", "-1"), true);
        yield return new Row("Clearable<int>", "Minimum(5)", "Clearable<int>.Unchanged", null);
        yield return new Row("Clearable<int>", "Minimum(5)", "Clearable<int>.Cleared", null);
        yield return new Row("Clearable<int>", "Minimum(5)", "Clearable<int>.Of(4)", Text("Minimum", "5"));
        yield return new Row("Clearable<int>", "Minimum(5)", "Clearable<int>.Of(5)", null);
        yield return new Row("Clearable<int>", "Maximum(5)", "Clearable<int>.Unchanged", null);
        yield return new Row("Clearable<int>", "Maximum(5)", "Clearable<int>.Cleared", null);
        yield return new Row("Clearable<int>", "Maximum(5)", "Clearable<int>.Of(6)", Text("Maximum", "5"));
        yield return new Row("Clearable<int>", "Maximum(5)", "Clearable<int>.Of(5)", null);
        yield return new Row("Clearable<double>", "Maximum(1)", "Clearable<double>.Of(double.NaN)", Text("Maximum", "1"));
    }

    // The message: custom text with every placeholder the kind takes, and a code.
    private static IEnumerable<Row> MessageRows()
    {
        yield return new Row("int", "Minimum(5, ErrorMessage = \"{Field}/{Name}: at least {Min} ({Min})\")", "4", "v/V: at least 5 (5)");
        yield return new Row("int", "Maximum(5, ErrorMessage = \"{Field}/{Name}: at most {Max} ({Max})\")", "6", "v/V: at most 5 (5)");
        yield return new Row("double", "Minimum(0.5, ErrorMessage = \"{Min}\")", "0.25", "0.5");
        yield return new Row("long", "Maximum(9007199254740993, ErrorMessage = \"{Max}\")", "9007199254740994", "9007199254740993");
        yield return new Row("decimal", "Minimum(1E-05, ErrorMessage = \"{Min}\")", "0m", "1E-05");
        yield return new Row("int", "Minimum(5, Code = \"low\")", "4", "V must be at least 5");
        yield return new Row("int", "Maximum(5, Code = \"high\", ErrorMessage = \"too much\")", "6", "too much");
    }

    private static readonly Lazy<Row[]> AllRows = new(() =>
        [.. IntegralRows().Concat(RealRows()).Concat(NullableRows()).Concat(WrapperRows()).Concat(MessageRows()).Distinct()]);

    private static readonly Lazy<(Assembly Assembly, GeneratorCompileHarness.Outcome Outcome)> Matrix = new(() =>
    {
        var classes = string.Concat(AllRows.Value.Select((row, i) =>
            $"public sealed class C{i} {{ [{row.Attribute}] public {row.Type} V {{ get; set; }} " +
            $"public static C{i} Make() => new() {{ V = {row.Value} }}; }}\n"));
        var compilation = GeneratorCompileHarness.Compile(
            "ValidationNumericRange",
            "using Neemle.ApiLite;\nusing Neemle.ApiLite.Validation;\nnamespace Probe;\n" + classes,
            GeneratorCompileHarness.PlatformReferences());
        var outcome = GeneratorCompileHarness.Run(compilation, new ValidationGenerator());
        return (GeneratorCompileHarness.EmitAndLoad(outcome), outcome);
    });

    public static TheoryData<string> Rows()
    {
        var data = new TheoryData<string>();
        foreach (var row in AllRows.Value) data.Add(row.ToString());
        return data;
    }

    private static string? Run(Assembly assembly, int index)
    {
        var type = assembly.GetType($"Probe.C{index}")!;
        var body = type.GetMethod("Make")!.Invoke(null, null)!;
        var validate = assembly.GetType("Neemle.ApiLite.Validation.GeneratedValidation")!.GetMethod("Validate", [type])!;
        return (string?)validate.Invoke(null, [body]);
    }

    [Theory(DisplayName = "the representation matrix, run on the compiled validator: bounds are inclusive and read in the member's own type")]
    [MemberData(nameof(Rows))]
    public void The_matrix(string row)
    {
        var index = Array.FindIndex(AllRows.Value, r => r.ToString() == row);

        Assert.Equal(AllRows.Value[index].Answer, Run(Matrix.Value.Assembly, index));
    }

    [Fact(DisplayName = "the matrix carries a row for each of the eleven types, each attribute, and the nullable of each")]
    public void The_matrix_covers_every_type()
    {
        foreach (var type in Integral.Concat(Real))
            foreach (var kind in new[] { "Minimum", "Maximum" })
            {
                Assert.Contains(AllRows.Value, r => r.Type == type && r.Attribute.StartsWith(kind, StringComparison.Ordinal) && r.Answer is null);
                Assert.Contains(AllRows.Value, r => r.Type == type && r.Attribute.StartsWith(kind, StringComparison.Ordinal) && r.Answer is not null);
                Assert.Contains(AllRows.Value, r => r.Type == type + "?" && r.Attribute.StartsWith(kind, StringComparison.Ordinal) && r.Value == "null");
            }
    }

    [Fact(DisplayName = "the emitted validators compile with no diagnostic of any severity, for every bound the matrix writes")]
    public void The_emitted_validators_compile_clean()
    {
        var outcome = Matrix.Value.Outcome;
        var generated = outcome.Output.SyntaxTrees.Single(t => t.FilePath.EndsWith("ApiLite.Validators.g.cs", StringComparison.Ordinal));

        var diagnostics = outcome.Output.GetDiagnostics().Where(d => d.Location.SourceTree == generated && d.Severity != DiagnosticSeverity.Hidden);

        Assert.Empty(diagnostics);
        // The one report of the matrix is the bound outside the range of its member (APIL-97): once for each such row, and
        // nothing else, so that what is written for the bound is still clean to compile.
        Assert.Equal(AllRows.Value.Count(r => r.Reported), outcome.Diagnostics.Length);
        Assert.All(outcome.Diagnostics, d =>
        {
            Assert.Equal("APILITE042", d.Id);
            Assert.Contains("a bound inside the range of", d.GetMessage(), StringComparison.Ordinal);
        });
    }

    [Fact(DisplayName = "an integral bound is written as an integer of the compared type: no double round trip")]
    public void An_integral_bound_is_not_a_double()
    {
        var generated = Matrix.Value.Outcome.Text("ApiLite.Validators.g.cs");

        Assert.Contains("(long)d.V < 9223372036854775807L", generated, StringComparison.Ordinal);
        Assert.Contains("(long)d.V > 9007199254740993L", generated, StringComparison.Ordinal);
        Assert.Contains("(ulong)d.V < 9223372036854775807UL", generated, StringComparison.Ordinal);
        Assert.Contains("(decimal)d.V < -1m", generated, StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------------------------------------------------
    // The text of the bound: the digits of EndpointEmit, and the same under any culture of the generator's process.
    // ------------------------------------------------------------------------------------------------------------

    private static readonly double[] Bounds =
    [
        1E-05, 1E+20, 0.1, 0.3, 1.5, -2.25, 123456.789, 1234567.891, 0.1234567890123456, 9007199254740993D, double.MaxValue,
        double.Epsilon, -0.5,
    ];

    private static string Messages(string type, string attribute, IEnumerable<string> bounds)
    {
        var members = string.Concat(bounds.Select((b, i) =>
            $"[{attribute}({b}, ErrorMessage = \"{{{(attribute == "Minimum" ? "Min" : "Max")}}}\")] public {type} V{i} {{ get; set; }}\n"));
        var compilation = GeneratorCompileHarness.Compile(
            "ValidationNumericText", "using Neemle.ApiLite.Validation;\nnamespace Probe;\npublic sealed class Body\n{\n" + members + "}\n",
            GeneratorCompileHarness.PlatformReferences());
        var outcome = GeneratorCompileHarness.Run(compilation, new ValidationGenerator());
        return GeneratorCompileHarness.Flat(outcome.Text("ApiLite.Validators.g.cs"));
    }

    [Theory(DisplayName = "{Min} and {Max} of a (double) bound read as EndpointEmit.Digits writes it")]
    [InlineData("double", "Minimum")]
    [InlineData("double", "Maximum")]
    [InlineData("float", "Minimum")]
    [InlineData("int", "Maximum")]
    [InlineData("decimal", "Minimum")]
    public void The_text_is_the_text_of_ApiParam(string type, string attribute)
    {
        var generated = Messages(type, attribute, Bounds.Select(b => b.ToString("R", CultureInfo.InvariantCulture)));

        foreach (var bound in Bounds)
            Assert.Contains($"return \"{EndpointEmit.Digits(bound)}\";", generated, StringComparison.Ordinal);
    }

    // The container runs in the invariant-globalization mode, where no named culture exists, so a culture that writes
    // numbers otherwise is built from the invariant one: a decimal comma, a group point and a minus sign that is not "-".
    [Theory(DisplayName = "[SEC][UC-025] the text of a bound does not depend on the number format of the culture the generator runs in")]
    [InlineData(",", ".", "\u2212")]
    [InlineData(".", ",", "~")]
    [InlineData("\u066B", "\u066C", "-")]
    public void The_text_does_not_depend_on_the_culture(string decimalSeparator, string groupSeparator, string negativeSign)
    {
        var culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        culture.NumberFormat.NumberDecimalSeparator = decimalSeparator;
        culture.NumberFormat.NumberGroupSeparator = groupSeparator;
        culture.NumberFormat.NegativeSign = negativeSign;
        var current = CultureInfo.CurrentCulture;
        // Only the culture of this thread, which the generator run inherits: the process-wide default would leak into
        // the tests that run beside this one.
        CultureInfo.CurrentCulture = culture;
        try
        {
            Assert.Equal("1,5", 1.5.ToString(culture).Replace(decimalSeparator, ","));
            var generated = Messages("double", "Minimum", ["1234567.891", "0.5", "-2.25", "1E-05"]);
            var whole = Messages("long", "Maximum", ["1234567", "-9007199254740993"]);
            var exact = Messages("decimal", "Maximum", ["0.1234567890123456"]);

            foreach (var text in new[] { "1234567.891", "0.5", "-2.25", "1E-05" })
                Assert.Contains($"return \"{text}\";", generated, StringComparison.Ordinal);
            foreach (var text in new[] { "1234567", "-9007199254740993" })
                Assert.Contains($"return \"{text}\";", whole, StringComparison.Ordinal);
            Assert.Contains("return \"0.1234567890123456\";", exact, StringComparison.Ordinal);
            Assert.Contains("0.1234567890123456m", exact, StringComparison.Ordinal);
        }
        finally
        {
            CultureInfo.CurrentCulture = current;
        }
    }

    // ------------------------------------------------------------------------------------------------------------
    // The registry rows and the attributes.
    // ------------------------------------------------------------------------------------------------------------

    [Fact(DisplayName = "the registry rows of [Minimum] and [Maximum]: names, tokens, codes, templates, strictness and keywords")]
    public void The_registry_rows()
    {
        var minimum = ValidationKinds.All[4];
        var maximum = ValidationKinds.All[5];

        Assert.Equal(13, ValidationKinds.All.Count);
        Assert.Equal(("Neemle.ApiLite.Validation.MinimumAttribute", "minimum", "minimum", "{Name} must be at least {Min}", true),
            (minimum.MetadataName, minimum.Kind, minimum.Code, minimum.Template, minimum.Strict));
        Assert.Equal(("Neemle.ApiLite.Validation.MaximumAttribute", "maximum", "maximum", "{Name} must be at most {Max}", true),
            (maximum.MetadataName, maximum.Kind, maximum.Code, maximum.Template, maximum.Strict));
        Assert.Equal(TemplatePlaceholder.Name | TemplatePlaceholder.Field | TemplatePlaceholder.Min, minimum.Allowed);
        Assert.Equal(TemplatePlaceholder.Name | TemplatePlaceholder.Field | TemplatePlaceholder.Max, maximum.Allowed);
        Assert.Equal("minimum", minimum.SchemaKeyword);
        Assert.Equal("maximum", maximum.SchemaKeyword);
        Assert.Equal(
            new[] { null, "format", "minLength", "maxLength" },
            ValidationKinds.All.Take(4).Select(kind => kind.SchemaKeyword));
        Assert.True(minimum.SeesInner);
        Assert.True(maximum.SeesInner);
        foreach (var name in new[] { "byte", "sbyte", "short", "ushort", "int", "uint", "long", "ulong", "float", "double", "decimal" })
        {
            Assert.Contains(name, minimum.AcceptedTypes, StringComparison.Ordinal);
            Assert.Contains(name, maximum.AcceptedTypes, StringComparison.Ordinal);
        }
    }

    [Fact(DisplayName = "the placeholder a rule takes: {Min} on [Minimum] and {Max} on [Maximum], and the other kind's is APILITE041")]
    public void A_placeholder_of_the_other_kind_is_refused()
    {
        var compilation = GeneratorCompileHarness.Compile(
            "ValidationNumericPlaceholder",
            """
            using Neemle.ApiLite.Validation;
            namespace Probe;
            public sealed class Body
            {
                [Minimum(1, ErrorMessage = "{Max}")] public int A { get; set; }
                [Maximum(1, ErrorMessage = "{Min}")] public int B { get; set; }
                [Minimum(1, ErrorMessage = "{Min} {Name}")] public int C { get; set; }
                [Maximum(1, ErrorMessage = "{Max} {Name}")] public int D { get; set; }
                [Minimum(1, Code = "1bad")] public int E { get; set; }
            }
            """,
            GeneratorCompileHarness.PlatformReferences());

        var outcome = GeneratorCompileHarness.Run(compilation, new ValidationGenerator());

        var ids = outcome.Diagnostics.Select(d => (d.Id, d.GetMessage())).ToArray();
        Assert.Equal(3, ids.Length);
        Assert.All(ids, d => Assert.Equal("APILITE041", d.Id));
        Assert.Contains(ids, d => d.Item2.Contains("'A'", StringComparison.Ordinal) && d.Item2.Contains("{Max}", StringComparison.Ordinal));
        Assert.Contains(ids, d => d.Item2.Contains("'B'", StringComparison.Ordinal) && d.Item2.Contains("{Min}", StringComparison.Ordinal));
        Assert.Contains(ids, d => d.Item2.Contains("'E'", StringComparison.Ordinal));
        var generated = GeneratorCompileHarness.Flat(outcome.Text("ApiLite.Validators.g.cs"));
        Assert.Contains("return \"1 C\";", generated, StringComparison.Ordinal);
        Assert.Contains("return \"1 D\";", generated, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "the rule read from the attribute carries its code, its template and its presence")]
    [InlineData("Minimum(5)", "int", "minimum", "{Name} must be at least {Min}", "Plain")]
    [InlineData("Maximum(5, Code = \"top\")", "int?", "top", "{Name} must be at most {Max}", "Plain")]
    [InlineData("Minimum(5, ErrorMessage = \"low\")", "Optional<int>", "minimum", "low", "OptionalInner")]
    [InlineData("Maximum(5)", "Clearable<int>", "maximum", "{Name} must be at most {Max}", "ClearableInner")]
    public void The_rule_read_from_the_attribute(string attribute, string type, string code, string template, string presence)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "ValidationNumericRead",
            $"using Neemle.ApiLite;\nusing Neemle.ApiLite.Validation;\nnamespace Probe;\npublic sealed class Body {{ [{attribute}] public {type} V {{ get; set; }} }}",
            GeneratorCompileHarness.PlatformReferences());
        var property = compilation.GetTypeByMetadataName("Probe.Body")!.GetMembers("V").OfType<IPropertySymbol>().Single();

        var rule = Assert.Single(ValidationRules.Read(property, true));

        Assert.Equal((code, template, presence), (rule.Code, rule.Template, rule.Presence.ToString()));
        Assert.Empty(ValidationRules.Refused(property, true, ValidationKinds.All));
    }

    [Fact(DisplayName = "an attribute the compiler could not bind reads as a bound of 0")]
    public void An_unbound_attribute_reads_as_zero()
    {
        var compilation = GeneratorCompileHarness.Compile(
            "ValidationNumericUnbound",
            "using Neemle.ApiLite.Validation;\nnamespace Probe;\npublic sealed class Body { [Minimum] public int A { get; set; } [Maximum(\"x\")] public int B { get; set; } }",
            GeneratorCompileHarness.PlatformReferences(),
            doesNotCompile: new GeneratorCompileHarness.Uncompilable(
                "both bounds are written so the compiler cannot bind them",
                "CS1729 'MinimumAttribute' does not contain a constructor that takes 0 arguments",
                "CS1503 Argument 1: cannot convert from 'string' to 'long'"));
        var body = compilation.GetTypeByMetadataName("Probe.Body")!;

        var rules = body.GetMembers().OfType<IPropertySymbol>().SelectMany(p => ValidationRules.Read(p, true)).ToArray();

        Assert.Equal(2, rules.Length);
        Assert.All(rules, rule => Assert.Equal("0", rule.Args[3]));
    }

    [Fact(DisplayName = "[Minimum] and [Maximum] are public attributes on a property or a parameter, with a (long) and a (double) constructor")]
    public void The_attribute_surface()
    {
        foreach (var type in new[] { typeof(MinimumAttribute), typeof(MaximumAttribute) })
        {
            var usage = type.GetCustomAttribute<AttributeUsageAttribute>()!;
            Assert.Equal(AttributeTargets.Property | AttributeTargets.Parameter, usage.ValidOn);
            Assert.True(type.IsPublic);
            Assert.True(type.IsSealed);
            Assert.Equal(
                [typeof(double), typeof(long)],
                type.GetConstructors().Select(c => Assert.Single(c.GetParameters()).ParameterType).OrderBy(t => t.Name).ToArray());
            Assert.Equal(typeof(string), type.GetProperty("ErrorMessage")!.PropertyType);
            Assert.Equal(typeof(string), type.GetProperty("Code")!.PropertyType);
            Assert.NotNull(type.GetProperty("ErrorMessage")!.SetMethod);
            Assert.NotNull(type.GetProperty("Code")!.SetMethod);
        }
    }

    [Fact(DisplayName = "the attributes hold their message and code, and take either constructor")]
    public void The_attributes_hold_a_message_and_a_code()
    {
        var minimum = new MinimumAttribute(1L) { ErrorMessage = "low", Code = "lo" };
        var maximum = new MaximumAttribute(1L) { ErrorMessage = "high", Code = "hi" };

        Assert.Equal(("low", "lo", "high", "hi"), (minimum.ErrorMessage, minimum.Code, maximum.ErrorMessage, maximum.Code));
        Assert.Null(new MinimumAttribute(1.5).ErrorMessage);
        Assert.Null(new MaximumAttribute(1.5).Code);
    }

    [Theory(DisplayName = "[Minimum(1)] and [Maximum(1)] on an action parameter report APILITE006 and nothing else")]
    [InlineData("Minimum")]
    [InlineData("Maximum")]
    public void An_action_parameter_with_a_bound_is_APILITE006(string attribute)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "ValidationNumericParameter",
            $$"""
            using Neemle.ApiLite;
            using Neemle.ApiLite.Validation;
            namespace Probe;
            [ApiController("things")]
            public sealed class Things
            {
                [Get("v")]
                public System.Threading.Tasks.Task A([{{attribute}}(1)] int x) => System.Threading.Tasks.Task.CompletedTask;
            }
            """,
            GeneratorCompileHarness.ShippedReferences());

        var outcome = GeneratorCompileHarness.Run(compilation, new ApiGenerator());

        Assert.Equal(["APILITE006"], outcome.Diagnostics.Select(d => d.Id).ToArray());
        Assert.Equal(DiagnosticSeverity.Error, Assert.Single(outcome.Diagnostics).Severity);
    }
}
