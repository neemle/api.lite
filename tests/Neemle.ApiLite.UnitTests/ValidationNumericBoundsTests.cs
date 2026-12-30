using System.Reflection;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Neemle.ApiLite.Validation;
using Xunit;
using static System.StringComparison;

namespace Neemle.ApiLite.Tests;

// APIL-97 (APIL-72 L09): exclusive bounds and bound sanity checks for [Minimum] and [Maximum]. Part one runs the
// compiled validator for Exclusive (AC1). Part two is the report the generator adds to L08's (AC2, AC5): a whole-number
// bound outside the member's own integral range, and a Minimum above a Maximum on one member, each one APILITE042 Error
// at the attribute, a bound reported once. Part three is the registry (AC3): the exclusive keywords in the form of the
// OpenAPI version the library emits, pinned.
[Trait("Layer", "Unit")]
public sealed class ValidationNumericBoundsTests
{
    private const string Id = "APILITE042";

    private const string SourcePath = "/proj/Probe.cs";

    // ------------------------------------------------------------------------------------------------------------
    // Part one: Exclusive, on the validator the generator emitted, compiled and invoked.
    // ------------------------------------------------------------------------------------------------------------

    // One row: the member's type, the attributes as written, the value the member holds, and the answer (null: accepted).
    public sealed record Row(string Type, string Attribute, string Value, string? Answer)
    {
        public override string ToString() => $"{Type} [{Attribute}] = {Value} -> {Answer ?? "accepted"}";
    }

    private static string Greater(string bound) => $"V must be greater than {bound}";

    private static string Less(string bound) => $"V must be less than {bound}";

    private static string AtLeast(string bound) => $"V must be at least {bound}";

    private static string AtMost(string bound) => $"V must be at most {bound}";

    private static string Number(string type, string digits) => type switch
    {
        "float" => digits + "f",
        "decimal" => digits + "m",
        "ulong" => digits + "UL",
        "long" => digits + "L",
        _ => digits,
    };

    // The boundary of an exclusive bound on every type that has a shape of its own: the bound itself is refused, the
    // value one above (below) it is accepted, and the inclusive bound still accepts the bound itself.
    private static IEnumerable<Row> BoundaryRows()
    {
        foreach (var type in new[] { "long", "ulong", "decimal", "double", "float", "int", "byte" })
        {
            string N(string digits) => Number(type, digits);
            yield return new Row(type, "Minimum(5, Exclusive = true)", N("4"), Greater("5"));
            yield return new Row(type, "Minimum(5, Exclusive = true)", N("5"), Greater("5"));
            yield return new Row(type, "Minimum(5, Exclusive = true)", N("6"), null);
            yield return new Row(type, "Maximum(5, Exclusive = true)", N("6"), Less("5"));
            yield return new Row(type, "Maximum(5, Exclusive = true)", N("5"), Less("5"));
            yield return new Row(type, "Maximum(5, Exclusive = true)", N("4"), null);
            yield return new Row(type, "Minimum(5, Exclusive = false)", N("4"), AtLeast("5"));
            yield return new Row(type, "Minimum(5, Exclusive = false)", N("5"), null);
            yield return new Row(type, "Maximum(5, Exclusive = false)", N("6"), AtMost("5"));
            yield return new Row(type, "Maximum(5, Exclusive = false)", N("5"), null);
            yield return new Row(type, "Minimum(5)", N("5"), null);
            yield return new Row(type, "Maximum(5)", N("5"), null);
        }
    }

    // The limits of a type are no special case: the bound itself is refused, one step inside is accepted.
    private static IEnumerable<Row> LimitRows()
    {
        yield return new Row("long", "Minimum(long.MaxValue, Exclusive = true)", "long.MaxValue", Greater("9223372036854775807"));
        yield return new Row("long", "Maximum(long.MinValue, Exclusive = true)", "long.MinValue", Less("-9223372036854775808"));
        yield return new Row("long", "Minimum(long.MaxValue - 1, Exclusive = true)", "long.MaxValue", null);
        yield return new Row("long", "Maximum(long.MinValue + 1, Exclusive = true)", "long.MinValue", null);
        yield return new Row("long", "Minimum(9007199254740993, Exclusive = true)", "9007199254740993", Greater("9007199254740993"));
        yield return new Row("long", "Minimum(9007199254740993, Exclusive = true)", "9007199254740994", null);
        yield return new Row("ulong", "Minimum(0, Exclusive = true)", "0UL", Greater("0"));
        yield return new Row("ulong", "Minimum(0, Exclusive = true)", "1UL", null);
        yield return new Row("ulong", "Maximum(0, Exclusive = true)", "0UL", Less("0"));
        yield return new Row("ulong", "Maximum(0, Exclusive = true)", "1UL", Less("0"));
        yield return new Row("ulong", "Maximum(long.MaxValue, Exclusive = true)", "9223372036854775807UL", Less("9223372036854775807"));
        yield return new Row("ulong", "Maximum(long.MaxValue, Exclusive = true)", "9223372036854775806UL", null);
        yield return new Row("byte", "Minimum(254, Exclusive = true)", "byte.MaxValue", null);
        yield return new Row("byte", "Minimum(254, Exclusive = true)", "(byte)254", Greater("254"));
        yield return new Row("byte", "Maximum(1, Exclusive = true)", "(byte)0", null);
        yield return new Row("byte", "Maximum(1, Exclusive = true)", "(byte)1", Less("1"));
        yield return new Row("sbyte", "Maximum(sbyte.MinValue + 1, Exclusive = true)", "sbyte.MinValue", null);
        yield return new Row("sbyte", "Maximum(sbyte.MinValue + 1, Exclusive = true)", "(sbyte)-127", Less("-127"));
    }

    // A bound written with the (double) constructor: a decimal compares in decimal, a float and a double compare as a
    // double, an integral member compares in decimal (a fraction between two integers).
    private static IEnumerable<Row> FractionalRows()
    {
        yield return new Row("decimal", "Minimum(0.1, Exclusive = true)", "0.1m", Greater("0.1"));
        yield return new Row("decimal", "Minimum(0.1, Exclusive = true)", "0.1000000000000000000000000001m", null);
        yield return new Row("decimal", "Maximum(0.1, Exclusive = true)", "0.1m", Less("0.1"));
        yield return new Row("decimal", "Maximum(0.1, Exclusive = true)", "0.0999999999999999999999999999m", null);
        yield return new Row("double", "Minimum(0.5, Exclusive = true)", "0.5", Greater("0.5"));
        yield return new Row("double", "Minimum(0.5, Exclusive = true)", "0.5000000000000001", null);
        yield return new Row("double", "Maximum(0.5, Exclusive = true)", "0.5", Less("0.5"));
        yield return new Row("double", "Maximum(0.5, Exclusive = true)", "0.49999999999999994", null);
        yield return new Row("float", "Minimum(0.5, Exclusive = true)", "0.5f", Greater("0.5"));
        yield return new Row("float", "Maximum(0.5, Exclusive = true)", "0.5f", Less("0.5"));
        yield return new Row("float", "Maximum(0.5, Exclusive = true)", "0.25f", null);
        yield return new Row("int", "Minimum(1.5, Exclusive = true)", "1", Greater("1.5"));
        yield return new Row("int", "Minimum(1.5, Exclusive = true)", "2", null);
        yield return new Row("int", "Maximum(1.5, Exclusive = true)", "2", Less("1.5"));
        yield return new Row("int", "Maximum(1.5, Exclusive = true)", "1", null);
        yield return new Row("double", "Maximum(1E+30, Exclusive = true)", "1E+30", Less("1E+30"));
        yield return new Row("double", "Maximum(1E+30, Exclusive = true)", "9.9E+29", null);
    }

    // A double or a float member: the infinities and NaN are no number a bound is meant to meet, exclusive or not.
    private static IEnumerable<Row> NotANumberRows()
    {
        foreach (var type in new[] { "double", "float", "double?", "float?" })
            foreach (var bad in new[] { "NaN", "PositiveInfinity", "NegativeInfinity" })
            {
                var name = type.TrimEnd('?');
                yield return new Row(type, "Minimum(0, Exclusive = true)", $"{name}.{bad}", Greater("0"));
                yield return new Row(type, "Maximum(0, Exclusive = true)", $"{name}.{bad}", Less("0"));
            }

        yield return new Row("double?", "Minimum(0, Exclusive = true)", "0D", Greater("0"));
        yield return new Row("double?", "Minimum(0, Exclusive = true)", "1D", null);
        yield return new Row("double?", "Maximum(0, Exclusive = true)", "0D", Less("0"));
        yield return new Row("double?", "Maximum(0, Exclusive = true)", "-1D", null);
        yield return new Row("float?", "Maximum(0, Exclusive = true)", "0f", Less("0"));
        yield return new Row("float?", "Minimum(0, Exclusive = true)", "0f", Greater("0"));
    }

    private static IEnumerable<Row> NullableAndWrapperRows()
    {
        foreach (var type in new[] { "int?", "long?", "ulong?", "decimal?" })
        {
            string N(string digits) => Number(type.TrimEnd('?'), digits);
            yield return new Row(type, "Minimum(5, Exclusive = true)", "null", null);
            yield return new Row(type, "Minimum(5, Exclusive = true)", N("5"), Greater("5"));
            yield return new Row(type, "Minimum(5, Exclusive = true)", N("6"), null);
            yield return new Row(type, "Maximum(5, Exclusive = true)", "null", null);
            yield return new Row(type, "Maximum(5, Exclusive = true)", N("5"), Less("5"));
            yield return new Row(type, "Maximum(5, Exclusive = true)", N("4"), null);
        }

        yield return new Row("Optional<int>", "Minimum(5, Exclusive = true)", "Optional<int>.Absent", null);
        yield return new Row("Optional<int>", "Minimum(5, Exclusive = true)", "Optional<int>.Of(5)", Greater("5"));
        yield return new Row("Optional<int>", "Minimum(5, Exclusive = true)", "Optional<int>.Of(6)", null);
        yield return new Row("Optional<int?>", "Maximum(5, Exclusive = true)", "Optional<int?>.Of(null)", null);
        yield return new Row("Optional<int?>", "Maximum(5, Exclusive = true)", "Optional<int?>.Of(5)", Less("5"));
        yield return new Row("Optional<double>", "Minimum(0, Exclusive = true)", "Optional<double>.Of(0D)", Greater("0"));
        yield return new Row("Optional<double>", "Minimum(0, Exclusive = true)", "Optional<double>.Of(double.NaN)", Greater("0"));
        yield return new Row("Clearable<int>", "Maximum(5, Exclusive = true)", "Clearable<int>.Unchanged", null);
        yield return new Row("Clearable<int>", "Maximum(5, Exclusive = true)", "Clearable<int>.Cleared", null);
        yield return new Row("Clearable<int>", "Maximum(5, Exclusive = true)", "Clearable<int>.Of(5)", Less("5"));
        yield return new Row("Clearable<int>", "Maximum(5, Exclusive = true)", "Clearable<int>.Of(4)", null);
        yield return new Row("Clearable<decimal>", "Minimum(0.5, Exclusive = true)", "Clearable<decimal>.Of(0.5m)", Greater("0.5"));
    }

    // The message: the exclusive default, an ErrorMessage that overrides it, a Code that is no part of the text.
    private static IEnumerable<Row> MessageRows()
    {
        yield return new Row("int", "Minimum(5, Exclusive = true, ErrorMessage = \"{Field}/{Name} over {Min}\")", "5", "v/V over 5");
        yield return new Row("int", "Maximum(5, Exclusive = true, ErrorMessage = \"{Field}/{Name} under {Max}\")", "5", "v/V under 5");
        yield return new Row("double", "Minimum(0.5, Exclusive = true, ErrorMessage = \"{Min}\")", "0.5", "0.5");
        yield return new Row("int", "Minimum(5, Exclusive = true, Code = \"low\")", "5", Greater("5"));
        yield return new Row("int", "Maximum(5, Code = \"high\", Exclusive = true)", "5", Less("5"));
        yield return new Row("int", "Minimum(5, Exclusive = false, ErrorMessage = \"floor {Min}\")", "4", "floor 5");
    }

    // Both bounds on one member: the inclusive pair at equal values accepts exactly that value; two exclusive bounds
    // refuse both ends.
    private static IEnumerable<Row> PairRows()
    {
        yield return new Row("int", "Minimum(5), Maximum(5)", "5", null);
        yield return new Row("int", "Minimum(5), Maximum(5)", "4", AtLeast("5"));
        yield return new Row("int", "Minimum(5), Maximum(5)", "6", AtMost("5"));
        yield return new Row("int", "Minimum(1, Exclusive = true), Maximum(3, Exclusive = true)", "1", Greater("1"));
        yield return new Row("int", "Minimum(1, Exclusive = true), Maximum(3, Exclusive = true)", "2", null);
        yield return new Row("int", "Minimum(1, Exclusive = true), Maximum(3, Exclusive = true)", "3", Less("3"));
        yield return new Row("double", "Minimum(0.5, Exclusive = true), Maximum(1.5)", "1.5", null);
        yield return new Row("double", "Minimum(0.5, Exclusive = true), Maximum(1.5)", "0.5", Greater("0.5"));
        yield return new Row("decimal", "Minimum(0.5), Maximum(1.5, Exclusive = true)", "1.5m", Less("1.5"));
        yield return new Row("decimal", "Minimum(0.5), Maximum(1.5, Exclusive = true)", "0.5m", null);
    }

    private static readonly Lazy<Row[]> AllRows = new(() =>
    [
        .. BoundaryRows().Concat(LimitRows()).Concat(FractionalRows()).Concat(NotANumberRows())
            .Concat(NullableAndWrapperRows()).Concat(MessageRows()).Concat(PairRows()).Distinct(),
    ]);

    private static readonly Lazy<(Assembly Assembly, GeneratorCompileHarness.Outcome Outcome)> Matrix = new(() =>
    {
        var classes = string.Concat(AllRows.Value.Select((row, i) =>
            $"public sealed class C{i} {{ [{row.Attribute}] public {row.Type} V {{ get; set; }} " +
            $"public static C{i} Make() => new() {{ V = {row.Value} }}; }}\n"));
        var compilation = GeneratorCompileHarness.Compile(
            "ValidationNumericBounds",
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

    [Theory(DisplayName = "[UC-028] Exclusive, run on the compiled validator: the bound itself is refused, the next value is accepted, the text says so")]
    [MemberData(nameof(Rows))]
    public void The_exclusive_matrix(string row)
    {
        var index = Array.FindIndex(AllRows.Value, r => r.ToString() == row);

        Assert.Equal(AllRows.Value[index].Answer, Run(Matrix.Value.Assembly, index));
    }

    [Fact(DisplayName = "[UC-028] the exclusive matrix compiles with no diagnostic of any severity")]
    public void The_exclusive_validators_compile_clean()
    {
        var outcome = Matrix.Value.Outcome;
        var generated = outcome.Output.SyntaxTrees.Single(t => t.FilePath.EndsWith("ApiLite.Validators.g.cs", Ordinal));

        var diagnostics = outcome.Output.GetDiagnostics().Where(d => d.Location.SourceTree == generated && d.Severity != DiagnosticSeverity.Hidden);

        Assert.Empty(diagnostics);
        Assert.Empty(outcome.Diagnostics);
    }

    [Fact(DisplayName = "[UC-028] an exclusive bound is written with a strict operator: the refusal is <= or >=, a double also refuses what is not above")]
    public void An_exclusive_bound_is_a_strict_operator()
    {
        var generated = Matrix.Value.Outcome.Text("ApiLite.Validators.g.cs");

        Assert.Contains("(long)d.V <= 5L", generated, Ordinal);
        Assert.Contains("(long)d.V >= 5L", generated, Ordinal);
        Assert.Contains("!((double)d.V > 0.5D)", generated, Ordinal);
        Assert.Contains("!((double)d.V < 0.5D)", generated, Ordinal);
    }

    // ------------------------------------------------------------------------------------------------------------
    // The rule read from the attribute: the exclusive text, the flag, the code.
    // ------------------------------------------------------------------------------------------------------------

    [Theory(DisplayName = "[UC-028] the rule read from an exclusive attribute carries the exclusive text and the flag; ErrorMessage and Code are kept")]
    [InlineData("Minimum(5, Exclusive = true)", "minimum", "{Name} must be greater than {Min}", "exclusive")]
    [InlineData("Maximum(5, Exclusive = true)", "maximum", "{Name} must be less than {Max}", "exclusive")]
    [InlineData("Minimum(5, Exclusive = false)", "minimum", "{Name} must be at least {Min}", "")]
    [InlineData("Maximum(5)", "maximum", "{Name} must be at most {Max}", "")]
    [InlineData("Minimum(5, Exclusive = true, Code = \"top\")", "top", "{Name} must be greater than {Min}", "exclusive")]
    [InlineData("Maximum(5, Exclusive = true, ErrorMessage = \"mine\")", "maximum", "mine", "exclusive")]
    public void The_rule_read_from_the_attribute(string attribute, string code, string template, string exclusive)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "ValidationNumericBoundsRead",
            $"using Neemle.ApiLite.Validation;\nnamespace Probe;\npublic sealed class Body {{ [{attribute}] public int? V {{ get; set; }} }}",
            GeneratorCompileHarness.PlatformReferences());
        var property = compilation.GetTypeByMetadataName("Probe.Body")!.GetMembers("V").OfType<IPropertySymbol>().Single();

        var rule = Assert.Single(ValidationRules.Read(property, true));

        Assert.Equal((code, template, 5, exclusive), (rule.Code, rule.Template, rule.Args.Length, rule.Args[4]));
    }

    [Fact(DisplayName = "[UC-028] the other kinds read no exclusive flag: their rules keep the arguments they had")]
    public void The_other_kinds_keep_their_arguments()
    {
        var compilation = GeneratorCompileHarness.Compile(
            "ValidationNumericBoundsOthers",
            "using Neemle.ApiLite.Validation;\nnamespace Probe;\npublic sealed class Body { [Required, MinLength(1), MaxLength(2), Email] public string V { get; set; } = \"\"; }",
            GeneratorCompileHarness.PlatformReferences());
        var property = compilation.GetTypeByMetadataName("Probe.Body")!.GetMembers("V").OfType<IPropertySymbol>().Single();

        var rules = ValidationRules.Read(property, true);

        Assert.Equal(4, rules.Count);
        Assert.All(rules, rule => Assert.True(rule.Args.Length <= 1));
        Assert.All(ValidationKinds.All.Take(4), kind => Assert.Null(kind.ExclusiveTemplate));
    }

    [Fact(DisplayName = "[UC-028] [Minimum] and [Maximum] take Exclusive as a named bool, false when it is not written")]
    public void The_attributes_take_Exclusive()
    {
        foreach (var type in new[] { typeof(MinimumAttribute), typeof(MaximumAttribute) })
        {
            var property = type.GetProperty("Exclusive")!;
            Assert.Equal(typeof(bool), property.PropertyType);
            Assert.NotNull(property.GetMethod);
            Assert.NotNull(property.SetMethod);
        }

        Assert.False(new MinimumAttribute(1L).Exclusive);
        Assert.False(new MaximumAttribute(1.5).Exclusive);
        Assert.True(new MinimumAttribute(1L) { Exclusive = true }.Exclusive);
        Assert.True(new MaximumAttribute(1.5) { Exclusive = true }.Exclusive);
    }

    // ------------------------------------------------------------------------------------------------------------
    // Part two: the bound sanity report. Each case is one APILITE042 Error at the attribute, the reason where the
    // accepted types are; the code written for the member still compiles (report-only, as L08).
    // ------------------------------------------------------------------------------------------------------------

    private static GeneratorCompileHarness.Outcome Generate(
        string declarations, GeneratorCompileHarness.Uncompilable? doesNotCompile = null)
    {
        var source = "using System;\nusing Neemle.ApiLite;\nusing Neemle.ApiLite.Validation;\nnamespace Probe;\n" + declarations;
        var compilation = GeneratorCompileHarness.Compile(
            "ValidationNumericBoundsDiagnostic_" + Guid.NewGuid().ToString("N"),
            [GeneratorCompileHarness.Parse(source, path: SourcePath)],
            GeneratorCompileHarness.PlatformReferences(), doesNotCompile: doesNotCompile);
        return GeneratorCompileHarness.Run(compilation, new ValidationGenerator());
    }

    private static string TextAt(GeneratorCompileHarness.Outcome run, Diagnostic diagnostic) =>
        run.Output.SyntaxTrees.Single(t => t.FilePath == SourcePath).GetText().ToString(diagnostic.Location.SourceSpan);

    private static string Range(string type, string low, string high, string bound) =>
        $"a bound inside the range of {type} ({low} to {high}; {bound} is not)";

    private static readonly string[] Names = ["byte", "sbyte", "short", "ushort", "int", "uint", "long", "ulong"];

    public static TheoryData<string, string, string> OutOfRangeBounds() => new()
    {
        { "Maximum(300)", "byte", Range("byte", "0", "255", "300") },
        { "Maximum(256)", "byte", Range("byte", "0", "255", "256") },
        { "Minimum(-1)", "byte", Range("byte", "0", "255", "-1") },
        { "Minimum(256)", "byte", Range("byte", "0", "255", "256") },
        { "Maximum(-1)", "byte", Range("byte", "0", "255", "-1") },
        { "Minimum(-129)", "sbyte", Range("sbyte", "-128", "127", "-129") },
        { "Maximum(128)", "sbyte", Range("sbyte", "-128", "127", "128") },
        { "Minimum(-32769)", "short", Range("short", "-32768", "32767", "-32769") },
        { "Maximum(32768)", "short", Range("short", "-32768", "32767", "32768") },
        { "Minimum(-1)", "ushort", Range("ushort", "0", "65535", "-1") },
        { "Maximum(65536)", "ushort", Range("ushort", "0", "65535", "65536") },
        { "Minimum(-2147483649)", "int", Range("int", "-2147483648", "2147483647", "-2147483649") },
        { "Maximum(2147483648)", "int", Range("int", "-2147483648", "2147483647", "2147483648") },
        { "Maximum(long.MaxValue)", "int", Range("int", "-2147483648", "2147483647", "9223372036854775807") },
        { "Minimum(long.MinValue)", "int", Range("int", "-2147483648", "2147483647", "-9223372036854775808") },
        { "Minimum(-1)", "uint", Range("uint", "0", "4294967295", "-1") },
        { "Maximum(4294967296)", "uint", Range("uint", "0", "4294967295", "4294967296") },
        { "Minimum(-1)", "ulong", Range("ulong", "0", "18446744073709551615", "-1") },
        { "Maximum(-1)", "ulong", Range("ulong", "0", "18446744073709551615", "-1") },
        { "Minimum(long.MinValue)", "ulong", Range("ulong", "0", "18446744073709551615", "-9223372036854775808") },
        // Optional and Clearable are read through, a Nullable is read through.
        { "Maximum(300)", "byte?", Range("byte", "0", "255", "300") },
        { "Minimum(-1)", "Optional<byte>", Range("byte", "0", "255", "-1") },
        { "Minimum(-1)", "Clearable<uint>", Range("uint", "0", "4294967295", "-1") },
        { "Maximum(70000)", "Optional<ushort?>", Range("ushort", "0", "65535", "70000") },
        { "Maximum(-1)", "ulong?", Range("ulong", "0", "18446744073709551615", "-1") },
        // The (double) constructor with a whole number: an integral bound is as exact as one of the (long) constructor.
        { "Maximum(300.0)", "byte", Range("byte", "0", "255", "300") },
        { "Minimum(-1.0)", "uint", Range("uint", "0", "4294967295", "-1") },
        { "Maximum(1E+19)", "long", Range("long", "-9223372036854775808", "9223372036854775807", "1E+19") },
        { "Minimum(-1E+19)", "long", Range("long", "-9223372036854775808", "9223372036854775807", "-1E+19") },
        { "Maximum(1E+20)", "ulong", Range("ulong", "0", "18446744073709551615", "1E+20") },
        // 2^64 as a double is one above the largest ulong.
        { "Maximum(1.8446744073709552E+19)", "ulong", Range("ulong", "0", "18446744073709551615", "1.8446744073709552E+19") },
        // An exclusive bound outside the range is outside it all the same.
        { "Maximum(300, Exclusive = true)", "byte", Range("byte", "0", "255", "300") },
        { "Minimum(-1, Exclusive = true)", "byte", Range("byte", "0", "255", "-1") },
    };

    [Theory(DisplayName = "[UC-028] a whole-number bound outside the range of an integral member is one APILITE042 Error at the attribute, with the reason")]
    [MemberData(nameof(OutOfRangeBounds))]
    public void An_out_of_range_bound_is_one_error(string attribute, string type, string reason)
    {
        var run = Generate($"public sealed class Body {{ [{attribute}] public {type} V {{ get; set; }} }}");

        var diagnostic = Assert.Single(run.Diagnostics);
        Assert.Equal(Id, diagnostic.Id);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal(attribute, TextAt(run, diagnostic));
        var message = diagnostic.GetMessage();
        Assert.Contains($"[{attribute[..attribute.IndexOf('(', Ordinal)]}]", message, Ordinal);
        Assert.Contains($"'{type}'", message, Ordinal);
        Assert.Contains("it takes " + reason, message, Ordinal);
        // The report is the build failing: what is written for the bound still compiles without an error.
        Assert.DoesNotContain(run.Output.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);
    }

    public static TheoryData<string, string> InRangeBounds() => new()
    {
        { "Maximum(255)", "byte" },
        { "Minimum(0)", "byte" },
        { "Minimum(-128)", "sbyte" },
        { "Maximum(127)", "sbyte" },
        { "Minimum(-32768)", "short" },
        { "Maximum(32767)", "short" },
        { "Maximum(65535)", "ushort" },
        { "Minimum(-2147483648)", "int" },
        { "Maximum(2147483647)", "int" },
        { "Maximum(4294967295)", "uint" },
        { "Minimum(long.MinValue)", "long" },
        { "Maximum(long.MaxValue)", "long" },
        { "Minimum(0)", "ulong" },
        { "Maximum(long.MaxValue)", "ulong" },
        { "Maximum(255)", "byte?" },
        { "Maximum(255)", "Optional<byte>" },
        { "Minimum(0)", "Clearable<uint>" },
        { "Maximum(255.0)", "byte" },
        { "Minimum(-128.0)", "sbyte" },
        { "Maximum(9.223372036854775E+18)", "long" },
        { "Maximum(1E+19)", "ulong" },
        { "Maximum(1.8446744073709550E+19)", "ulong" },
        // A bound a float or a double member compares as a double is in no integral range.
        { "Maximum(300)", "float" },
        { "Minimum(-1)", "double" },
        { "Maximum(70000)", "double?" },
        { "Maximum(300)", "decimal" },
        { "Minimum(-1)", "Optional<float>" },
        // A fractional bound on an integral member is sound, in range or not (comment ec6644eb, readings R3).
        { "Minimum(1.5)", "int" },
        { "Maximum(-0.5)", "byte" },
        { "Maximum(300.5)", "byte" },
        { "Minimum(-0.5)", "uint" },
        { "Minimum(-5000000000.5)", "int" },
    };

    [Theory(DisplayName = "[UC-028] a bound in the range of the member, a limit itself, a fraction, and any bound of a float, a double or a decimal report nothing")]
    [MemberData(nameof(InRangeBounds))]
    public void An_in_range_bound_reports_nothing(string attribute, string type)
    {
        var run = Generate($"public sealed class Body {{ [{attribute}] public {type} V {{ get; set; }} }}");

        Assert.Empty(run.Diagnostics);
    }

    [Fact(DisplayName = "[UC-028] the limits of each integral type, written as both bounds of one member, report nothing")]
    public void The_limits_themselves_are_in_range()
    {
        var limits = new Dictionary<string, (string Low, string High)>
        {
            ["byte"] = ("0", "255"), ["sbyte"] = ("-128", "127"), ["short"] = ("-32768", "32767"), ["ushort"] = ("0", "65535"),
            ["int"] = ("-2147483648", "2147483647"), ["uint"] = ("0", "4294967295"),
            ["long"] = ("long.MinValue", "long.MaxValue"), ["ulong"] = ("0", "long.MaxValue"),
        };
        Assert.Equal(Names.Order(), limits.Keys.Order());

        foreach (var (type, (low, high)) in limits)
            Assert.Empty(Generate($"public sealed class Body {{ [Minimum({low})] [Maximum({high})] public {type} V {{ get; set; }} }}").Diagnostics);
    }

    public static TheoryData<string, string, string> Pairs() => new()
    {
        // (attributes, type, the reason written for the pair)
        { "[Minimum(10)] [Maximum(5)]", "int", Pair("10", "", "5", "") },
        { "[Minimum(6)] [Maximum(5)]", "int", Pair("6", "", "5", "") },
        { "[Minimum(5)] [Maximum(5, Exclusive = true)]", "int", Pair("5", "", "5", " (exclusive)") },
        { "[Minimum(5, Exclusive = true)] [Maximum(5)]", "int", Pair("5", " (exclusive)", "5", "") },
        { "[Minimum(5, Exclusive = true)] [Maximum(5, Exclusive = true)]", "int", Pair("5", " (exclusive)", "5", " (exclusive)") },
        { "[Minimum(1)] [Maximum(0.5)]", "int", Pair("1", "", "0.5", "") },
        { "[Minimum(1.5)] [Maximum(1)]", "long", Pair("1.5", "", "1", "") },
        { "[Minimum(1.5)] [Maximum(0.5)]", "double", Pair("1.5", "", "0.5", "") },
        { "[Minimum(0.5, Exclusive = true)] [Maximum(0.5)]", "double", Pair("0.5", " (exclusive)", "0.5", "") },
        { "[Minimum(1)] [Maximum(0.5)]", "float", Pair("1", "", "0.5", "") },
        { "[Minimum(1E+30)] [Maximum(1E+29)]", "double", Pair("1E+30", "", "1E+29", "") },
        { "[Minimum(0.2)] [Maximum(0.1)]", "decimal", Pair("0.2", "", "0.1", "") },
        { "[Minimum(0.1, Exclusive = true)] [Maximum(0.1)]", "decimal?", Pair("0.1", " (exclusive)", "0.1", "") },
        { "[Minimum(10)] [Maximum(5)]", "Optional<int>", Pair("10", "", "5", "") },
        { "[Minimum(10)] [Maximum(5)]", "Clearable<int>", Pair("10", "", "5", "") },
        { "[Minimum(10)] [Maximum(5)]", "ulong", Pair("10", "", "5", "") },
        { "[Minimum(9007199254740993)] [Maximum(9007199254740992)]", "long", Pair("9007199254740993", "", "9007199254740992", "") },
        { "[Minimum(9007199254740993)] [Maximum(9007199254740992)]", "decimal", Pair("9007199254740993", "", "9007199254740992", "") },
        { "[Minimum(9007199254740993)] [Maximum(9007199254740992)]", "ulong", Pair("9007199254740993", "", "9007199254740992", "") },
        // The order the attributes are written in is no matter: the report is at the [Maximum].
        { "[Maximum(5)] [Minimum(10)]", "int", Pair("10", "", "5", "") },
    };

    private static string Pair(string min, string minExclusive, string max, string maxExclusive) =>
        $"bounds that leave a number to accept (the minimum {min}{minExclusive} and the maximum {max}{maxExclusive} leave none)";

    [Theory(DisplayName = "[UC-028] a Minimum above a Maximum, or equal with either exclusive, is one APILITE042 Error at the [Maximum]")]
    [MemberData(nameof(Pairs))]
    public void A_contradicting_pair_is_one_error_at_the_maximum(string attributes, string type, string reason)
    {
        var run = Generate($"public sealed class Body {{ {attributes} public {type} V {{ get; set; }} }}");

        var diagnostic = Assert.Single(run.Diagnostics);
        Assert.Equal(Id, diagnostic.Id);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.StartsWith("Maximum(", TextAt(run, diagnostic), Ordinal);
        var message = diagnostic.GetMessage();
        Assert.Contains("[Maximum]", message, Ordinal);
        Assert.Contains("'V'", message, Ordinal);
        Assert.Contains("it takes " + reason, message, Ordinal);
        // Report-only: the rules are still written, and the build of what is written has no error.
        Assert.Contains("V must be", run.Text("ApiLite.Validators.g.cs"), Ordinal);
        Assert.DoesNotContain(run.Output.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);
    }

    public static TheoryData<string, string> SoundPairs() => new()
    {
        { "[Minimum(5)] [Maximum(5)]", "int" },
        { "[Minimum(4)] [Maximum(5)]", "int" },
        { "[Minimum(5, Exclusive = true)] [Maximum(6, Exclusive = true)]", "int" },
        { "[Minimum(0.5, Exclusive = true)] [Maximum(1)]", "int" },
        { "[Minimum(0.5)] [Maximum(0.5)]", "double" },
        { "[Minimum(0.5)] [Maximum(0.5)]", "decimal" },
        { "[Minimum(0.25)] [Maximum(0.5, Exclusive = true)]", "float" },
        { "[Minimum(5)] [Maximum(5)]", "int?" },
        { "[Minimum(5)] [Maximum(5)]", "Optional<int>" },
        { "[Maximum(5)] [Minimum(5)]", "Clearable<int>" },
        { "[Minimum(-1)] [Maximum(1)]", "sbyte" },
        { "[Minimum(long.MinValue)] [Maximum(long.MaxValue)]", "long" },
        // A float or a double compares as a double: two long bounds that are one double are equal, not above.
        { "[Minimum(9007199254740993)] [Maximum(9007199254740992)]", "double" },
        { "[Minimum(9007199254740993)] [Maximum(9007199254740992)]", "float" },
        { "[Minimum(1E+30)] [Maximum(1E+30)]", "double" },
        { "[Minimum(1)]", "int" },
        { "[Maximum(1)]", "int" },
        { "[Minimum(1)] [Minimum(2)]", "int" },
        { "[Maximum(2)] [Maximum(1)]", "int" },
    };

    private static readonly GeneratorCompileHarness.Uncompilable Repeated = new(
        "two rows write one bound twice",
        "CS0579 Duplicate 'Minimum' attribute",
        "CS0579 Duplicate 'Maximum' attribute");

    [Theory(DisplayName = "[UC-028] a Minimum at or below a Maximum, equal and inclusive, or one bound alone reports nothing")]
    [MemberData(nameof(SoundPairs))]
    public void A_sound_pair_reports_nothing(string attributes, string type)
    {
        var run = Generate($"public sealed class Body {{ {attributes} public {type} V {{ get; set; }} }}", Repeated);

        Assert.Empty(run.Diagnostics);
    }

    private static readonly GeneratorCompileHarness.Uncompilable Unbound = new(
        "the rows write a bound the compiler cannot bind",
        "CS1729 'MinimumAttribute' does not contain a constructor that takes 0 arguments",
        "CS1503 Argument 1: cannot convert from 'string' to 'long'");

    [Fact(DisplayName = "[UC-028] an attribute the compiler could not bind reads as a bound of 0, in range and in a pair")]
    public void An_unbound_attribute_is_a_bound_of_zero()
    {
        var alone = Generate(
            "public sealed class Body { [Minimum] public byte A { get; set; } "
                + "[Maximum(\"x\")] public int B { get; set; } }",
            Unbound);
        var pair = Generate("public sealed class Body { [Minimum] [Maximum(-1)] public int V { get; set; } }", Unbound);

        Assert.Empty(alone.Diagnostics);
        var diagnostic = Assert.Single(pair.Diagnostics);
        Assert.Equal("Maximum(-1)", TextAt(pair, diagnostic));
        Assert.Contains("it takes " + Pair("0", "", "-1", ""), diagnostic.GetMessage(), Ordinal);
    }

    [Fact(DisplayName = "[UC-028] a pair beside other rules of the member is judged all the same")]
    public void A_pair_beside_required_is_reported()
    {
        var run = Generate("public sealed class Body { [Required] [Minimum(1)] [Maximum(0)] public int? V { get; set; } }");

        Assert.Equal("Maximum(0)", TextAt(run, Assert.Single(run.Diagnostics)));
    }

    [Fact(DisplayName = "[UC-028] two bounds on two members are no pair")]
    public void Two_members_are_no_pair()
    {
        var run = Generate("""
            public sealed class Body
            {
                [Minimum(10)] public int A { get; set; }
                [Maximum(5)] public int B { get; set; }
            }
            """);

        Assert.Empty(run.Diagnostics);
    }

    [Fact(DisplayName = "[UC-028] a pair on two members of one type is reported for each member that contradicts, at its own [Maximum]")]
    public void Each_member_is_judged_alone()
    {
        var run = Generate("""
            public sealed class Body
            {
                [Minimum(10)] [Maximum(5)] public int A { get; set; }
                [Minimum(1)] [Maximum(5)] public int B { get; set; }
                [Minimum(7)] [Maximum(6)] public int C { get; set; }
            }
            """);

        var found = run.Diagnostics.Select(d => (TextAt(run, d), d.GetMessage().Contains("'A'", Ordinal) ? "A" : "C"))
            .OrderBy(t => t.Item1, StringComparer.Ordinal).ToArray();
        Assert.Equal([("Maximum(5)", "A"), ("Maximum(6)", "C")], found);
    }

    [Fact(DisplayName = "[UC-028] a bound L08 already reports is not reported again, and is no part of a pair")]
    public void A_bound_is_never_reported_twice()
    {
        var nan = Generate("public sealed class Body { [Minimum(double.NaN)] [Maximum(1)] public decimal V { get; set; } }");
        var nanMax = Generate("public sealed class Body { [Minimum(10)] [Maximum(double.NaN)] public decimal V { get; set; } }");
        var infinite = Generate("public sealed class Body { [Minimum(double.PositiveInfinity)] [Maximum(1)] public int V { get; set; } }");
        var big = Generate("public sealed class Body { [Minimum(1E+30)] [Maximum(1)] public decimal V { get; set; } }");
        var both = Generate("public sealed class Body { [Maximum(300)] [Minimum(1000)] public byte V { get; set; } }");
        var one = Generate("public sealed class Body { [Minimum(5)] [Maximum(-1)] public ulong V { get; set; } }");

        Assert.Equal("Minimum(double.NaN)", TextAt(nan, Assert.Single(nan.Diagnostics)));
        Assert.Contains("NaN", Assert.Single(nan.Diagnostics).GetMessage(), Ordinal);
        Assert.Equal("Maximum(double.NaN)", TextAt(nanMax, Assert.Single(nanMax.Diagnostics)));
        Assert.Equal("Minimum(double.PositiveInfinity)", TextAt(infinite, Assert.Single(infinite.Diagnostics)));
        Assert.Equal("Minimum(1E+30)", TextAt(big, Assert.Single(big.Diagnostics)));
        Assert.Equal(
            ["Maximum(300)", "Minimum(1000)"], both.Diagnostics.Select(d => TextAt(both, d)).Order(StringComparer.Ordinal).ToArray());
        Assert.All(both.Diagnostics, d => Assert.Contains("a bound inside the range of byte", d.GetMessage(), Ordinal));
        Assert.Equal("Maximum(-1)", TextAt(one, Assert.Single(one.Diagnostics)));
        Assert.Contains("a bound inside the range of ulong", one.Diagnostics.Single().GetMessage(), Ordinal);
    }

    [Fact(DisplayName = "[UC-028] a bound outside the range is one report for the bound, whatever else is wrong with the member")]
    public void A_range_report_and_a_pair_do_not_overlap()
    {
        var run = Generate("""
            public sealed class Body
            {
                [Minimum(300)] [Maximum(200)] public byte A { get; set; }
                [Minimum(-5)] [Maximum(-10)] public uint B { get; set; }
            }
            """);

        var messages = run.Diagnostics.Select(d => (TextAt(run, d), d.GetMessage())).OrderBy(m => m.Item1, StringComparer.Ordinal).ToArray();
        Assert.Equal(["Maximum(-10)", "Minimum(-5)", "Minimum(300)"], messages.Select(m => m.Item1).ToArray());
        Assert.All(messages, m => Assert.Contains("a bound inside the range of", m.Item2, Ordinal));
    }

    [Fact(DisplayName = "[UC-028] a pair split over a virtual member and its override is judged once, where the [Maximum] is, and a base that holds both once")]
    public void A_split_pair_is_reported_once()
    {
        var minOnBase = Generate("""
            public class Base { [Minimum(10)] public virtual int V { get; set; } }
            public sealed class Derived : Base { [Maximum(5)] public override int V { get; set; } }
            """);
        var maxOnBase = Generate("""
            public class Base { [Maximum(5)] public virtual int V { get; set; } }
            public sealed class Derived : Base { [Minimum(10)] public override int V { get; set; } }
            """);
        var both = Generate("""
            public class Base { [Minimum(10)] [Maximum(5)] public virtual int V { get; set; } }
            public class Derived : Base { public override int V { get; set; } }
            public sealed class Further : Derived { public override int V { get; set; } }
            """);

        Assert.Equal("Maximum(5)", TextAt(minOnBase, Assert.Single(minOnBase.Diagnostics)));
        Assert.Equal("Derived", TextAt(maxOnBase, Assert.Single(maxOnBase.Diagnostics)));
        Assert.Equal("Maximum(5)", TextAt(both, Assert.Single(both.Diagnostics)));
        Assert.Contains("'Base.V'", maxOnBase.Diagnostics.Single().GetMessage(), Ordinal);
    }

    [Fact(DisplayName = "[UC-028] a pair declared on a generic base is judged at the closed type that inherits it, once, and not at the open one")]
    public void A_generic_pair_is_judged_at_the_closed_type()
    {
        var run = Generate("""
            public class Box<T> { [Minimum(10)] [Maximum(5)] public virtual T Value { get; set; } = default!; }
            public sealed class IntBox : Box<int> { }
            public sealed class Open<U> : Box<U> { }
            """);

        var diagnostic = Assert.Single(run.Diagnostics);
        Assert.Equal("IntBox", TextAt(run, diagnostic));
        Assert.Contains("[Maximum]", diagnostic.GetMessage(), Ordinal);
        Assert.Contains("it takes " + Pair("10", "", "5", ""), diagnostic.GetMessage(), Ordinal);
    }

    [Fact(DisplayName = "[UC-028] a pair beside a bound that is not a number of the member is reported by the type gate alone")]
    public void The_type_gate_comes_first()
    {
        var run = Generate("public sealed class Body { [Minimum(10)] [Maximum(5)] public string V { get; set; } = \"\"; }");

        Assert.Equal(["Maximum(5)", "Minimum(10)"], run.Diagnostics.Select(d => TextAt(run, d)).Order(StringComparer.Ordinal).ToArray());
        Assert.All(run.Diagnostics, d => Assert.Contains("it takes byte, sbyte", d.GetMessage(), Ordinal));
    }

    [Fact(DisplayName = "[UC-028] a bad exclusive bound leaves the other rules of the type written")]
    public void A_reported_bound_leaves_the_other_rules()
    {
        var run = Generate("""
            public sealed class Body
            {
                [Minimum(10)] [Maximum(5)] public int Bad { get; set; }
                [Maximum(9, Exclusive = true)] public int Good { get; set; }
            }
            """);

        Assert.Equal(Id, Assert.Single(run.Diagnostics).Id);
        Assert.Contains("Good must be less than 9", run.Text("ApiLite.Validators.g.cs"), Ordinal);
    }

    // ------------------------------------------------------------------------------------------------------------
    // Part three: the registry. The keywords are registered and published by nothing yet (L20); they are written in the
    // form of the OpenAPI version the library emits.
    // ------------------------------------------------------------------------------------------------------------

    [Fact(DisplayName = "[UC-028] the registry rows of [Minimum] and [Maximum] carry the exclusive text and the exclusive keyword")]
    public void The_registry_carries_the_exclusive_forms()
    {
        var minimum = ValidationKinds.Minimum;
        var maximum = ValidationKinds.Maximum;

        Assert.Equal("{Name} must be greater than {Min}", minimum.ExclusiveTemplate);
        Assert.Equal("{Name} must be less than {Max}", maximum.ExclusiveTemplate);
        Assert.Equal("exclusiveMinimum", minimum.ExclusiveSchemaKeyword);
        Assert.Equal("exclusiveMaximum", maximum.ExclusiveSchemaKeyword);
        Assert.Equal("{Name} must be at least {Min}", minimum.Template);
        Assert.Equal("{Name} must be at most {Max}", maximum.Template);
        Assert.All(ValidationKinds.All.Take(4), kind => Assert.Null(kind.ExclusiveSchemaKeyword));
    }

    [Theory(DisplayName = "[UC-028] a bound is written in the form of the OpenAPI version: the boolean flag for 3.0, the number for 3.1")]
    [InlineData("3.0.3", "5", false, "\"minimum\":5")]
    [InlineData("3.0.3", "5", true, "\"minimum\":5,\"exclusiveMinimum\":true")]
    [InlineData("3.0.0", "-0.5", true, "\"minimum\":-0.5,\"exclusiveMinimum\":true")]
    [InlineData("3.1.0", "5", false, "\"minimum\":5")]
    [InlineData("3.1.0", "5", true, "\"exclusiveMinimum\":5")]
    [InlineData("3.1.1", "0.5", true, "\"exclusiveMinimum\":0.5")]
    public void A_minimum_is_written_in_the_form_of_the_version(string version, string bound, bool exclusive, string expected)
    {
        Assert.Equal(expected, ValidationKinds.Minimum.SchemaBound(version, bound, exclusive));
    }

    [Theory(DisplayName = "[UC-028] a maximum is written in the form of the OpenAPI version")]
    [InlineData("3.0.3", "5", false, "\"maximum\":5")]
    [InlineData("3.0.3", "5", true, "\"maximum\":5,\"exclusiveMaximum\":true")]
    [InlineData("3.1.0", "5", false, "\"maximum\":5")]
    [InlineData("3.1.0", "1E+30", true, "\"exclusiveMaximum\":1E+30")]
    public void A_maximum_is_written_in_the_form_of_the_version(string version, string bound, bool exclusive, string expected)
    {
        Assert.Equal(expected, ValidationKinds.Maximum.SchemaBound(version, bound, exclusive));
    }

    [Fact(DisplayName = "[UC-028] a kind with no exclusive keyword has no bound to write")]
    public void A_kind_without_a_keyword_writes_nothing()
    {
        Assert.All(ValidationKinds.All.Take(4), kind => Assert.Null(kind.SchemaBound("3.0.3", "5", true)));
    }

    // The form is the one the library's own OpenAPI version takes. A version bump of the library turns this test red,
    // and the form has then to be decided again (the 3.1 one is the number, the 3.0 one the flag).
    [Fact(DisplayName = "[UC-028] the OpenAPI the library emits is 3.0.3, so the exclusive bound is the boolean flag next to the bound")]
    public void The_emitted_version_is_pinned()
    {
        var info = new OpenApiInfo("t", "v");
        var served = ApiLiteExtensions.OpenApiDocument(new ApiLiteOptions { Title = "t", Version = "v" }, []);
        var composed = OpenApiDocument.Compose(info, "", "", []);

        string Version(string document)
        {
            using var parsed = JsonDocument.Parse(document);
            return parsed.RootElement.GetProperty("openapi").GetString()!;
        }

        Assert.Equal("3.0.3", info.OpenApi);
        Assert.Equal("3.0.3", Version(served));
        Assert.Equal("3.0.3", Version(composed));
        Assert.Equal(
            "\"minimum\":5,\"exclusiveMinimum\":true", ValidationKinds.Minimum.SchemaBound(Version(served), "5", true));
        Assert.Equal(
            "\"maximum\":5,\"exclusiveMaximum\":true", ValidationKinds.Maximum.SchemaBound(Version(composed), "5", true));
    }
}
