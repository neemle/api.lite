using System.Globalization;
using System.Reflection;
using System.Text;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ValidationMessageLiteralTests
{
    private sealed record Row(string Template, string Expected);

    private static Row Same(string text) => new(text, text);

    private static readonly IReadOnlyDictionary<string, Row> Rows = new Dictionary<string, Row>(StringComparer.Ordinal)
    {
        ["plain"] = Same("Name is required"),
        ["double quote"] = Same("say \"no\""),
        ["backslash"] = Same("a\\b"),
        ["trailing backslash"] = Same("ends with a backslash \\"),
        ["only a backslash"] = Same("\\"),
        ["backslash and n as two characters"] = Same("a\\nb"),
        ["backslash and quote"] = Same("a\\\"b"),
        ["backslash and u0041 as six characters"] = Same("\\u0041"),
        ["newline"] = Same("a\nb"),
        ["carriage return and newline"] = Same("a\r\nb"),
        ["tab"] = Same("a\tb"),
        ["form feed and vertical tab"] = Same("a\fb\vc"),
        ["nul"] = Same("a\u0000b"),
        ["unit separator and delete"] = Same("a\u001Fb\u007Fc"),
        ["next line U+0085"] = Same("a\u0085b"),
        ["line separator U+2028"] = Same("a\u2028b"),
        ["paragraph separator U+2029"] = Same("a\u2029b"),
        ["json fragment"] = Same("\",\"x\":\""),
        ["triple quote"] = Same("a \"\"\" b"),
        ["verbatim and interpolated openers"] = new("@\"a\"\"b\" $\"{{x}}\"", "@\"a\"\"b\" $\"{x}\""),
        ["braces"] = new("a{{b}}c", "a{b}c"),
        ["escaped braces only"] = new("{{}}", "{}"),
        ["comment and directive openers"] = Same("/* x */ // y\n#if DEBUG\n#endif"),
        ["non BMP character"] = Same("ok \uD83D\uDE00 done"),
        ["non BMP character at the end"] = Same("end \uD83D\uDE00"),
        ["lone high surrogate"] = Same("a\uD800b"),
        ["lone high surrogate at the end"] = Same("ab\uD83D"),
        ["lone low surrogate"] = Same("a\uDC00b"),
        ["reversed surrogate pair"] = Same("a\uDE00\uD83Db"),
        ["bidi override, byte order mark and U+FFFF"] = Same("a\u202Eb\uFEFFc\uFFFFd"),
        ["html"] = Same("<script>alert(\"x\")</script>"),
        ["ten thousand characters"] = Same(string.Concat(Enumerable.Repeat("ab\"\\x\u0001\n", 2000))[..10_000]),
    };

    private sealed record Kind(string Type, string Attribute, string Violating);

    private static readonly Kind[] Kinds =
    [
        new("Needed", "Required(ErrorMessage = {0})", ""),
        new("Mailed", "Email(ErrorMessage = {0})", "nobody"),
        new("Short", "MinLength(5, ErrorMessage = {0})", "abc"),
        new("Long", "MaxLength(3, ErrorMessage = {0})", "abcd"),
    ];

    public static TheoryData<string> RowNames()
    {
        var data = new TheoryData<string>();
        foreach (var name in Rows.Keys) data.Add(name);
        return data;
    }

    private static string Literal(string text)
    {
        var builder = new StringBuilder(text.Length + 2).Append('"');
        foreach (var c in text)
        {
            if (c == '"') builder.Append("\\\"");
            else if (c == '\\') builder.Append("\\\\");
            else if (c is >= ' ' and <= '~') builder.Append(c);
            else builder.Append("\\u").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
        }

        return builder.Append('"').ToString();
    }

    private static string Source(string template)
    {
        var types = string.Concat(Kinds.Select(k => $$"""
            public sealed class {{k.Type}} { [{{string.Format(CultureInfo.InvariantCulture, k.Attribute, Literal(template))}}] public string? V { get; set; } }

            """));
        var actions = string.Concat(Kinds.Select(k => $$"""
                [Post("{{k.Type.ToLowerInvariant()}}")]
                public Task<Outcome<{{k.Type}}>> {{k.Type}}Action({{k.Type}} body) => Task.FromResult(Outcome<{{k.Type}}>.Ok(body));

            """));
        return $$"""
            using System;
            using System.Threading.Tasks;
            using Neemle.ApiLite;
            using Neemle.ApiLite.Validation;

            namespace Probe;

            {{types}}
            [ApiController("probe")]
            public sealed class ProbeController
            {
            {{actions}}
            }
            """;
    }

    private static readonly BuildProperties JsonLite = new(new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["build_property.ApiLiteJson"] = "jsonlite",
    });

    private static GeneratorCompileHarness.Outcome Generate(string template) =>
        GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("ValidationMessageLiteral", Source(template), GeneratorCompileHarness.PlatformReferences()),
            JsonLite, new ApiGenerator(), new ValidationGenerator(), new JsonCodecGenerator());

    private static string? Refusal(Assembly assembly, Kind kind)
    {
        var model = assembly.GetType("Probe." + kind.Type)!;
        var instance = Activator.CreateInstance(model)!;
        model.GetProperty("V")!.SetValue(instance, kind.Violating);
        var validator = assembly.GetType("Neemle.ApiLite.Validation.GeneratedValidation")!;
        return (string?)validator.GetMethod("Validate", [model])!.Invoke(null, [instance]);
    }

    [Theory(DisplayName = "[SEC][UC-024] a hostile ErrorMessage text becomes a literal of a GeneratedValidation file that compiles and refuses with the text exactly, for each of the four kinds")]
    [MemberData(nameof(RowNames))]
    public void A_hostile_text_is_emitted_as_a_literal_that_compiles_and_refuses_with_the_text(string name)
    {
        var row = Rows[name];

        var run = Generate(row.Template);

        EndpointRuntimeHarness.AssertNoErrors("generator", run.Diagnostics);
        Assert.Contains("class GeneratedValidation", run.Text("ApiLite.Validators.g.cs"), StringComparison.Ordinal);
        EndpointRuntimeHarness.AssertNoErrors("compile", run.Output.GetDiagnostics());
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        var wrong = Kinds
            .Where(k => !string.Equals(row.Expected, Refusal(assembly, k), StringComparison.Ordinal))
            .Select(k => k.Type);

        Assert.Equal(string.Empty, string.Join(", ", wrong));
    }

    [Theory(DisplayName = "[SEC][UC-024] the generated validators file holds the text once per rule as a string literal that parses")]
    [InlineData("say \"no\"")]
    [InlineData("a\\b")]
    [InlineData("a\nb")]
    public void The_text_is_one_literal_per_rule(string template)
    {
        var run = Generate(template);
        EndpointRuntimeHarness.AssertNoErrors("generator", run.Diagnostics);
        var tree = run.Output.SyntaxTrees.Single(t => t.FilePath.EndsWith("ApiLite.Validators.g.cs", StringComparison.Ordinal));
        var root = tree.GetRoot();

        var literals = root.DescendantNodes()
            .OfType<Microsoft.CodeAnalysis.CSharp.Syntax.LiteralExpressionSyntax>()
            .Where(l => l.IsKind(Microsoft.CodeAnalysis.CSharp.SyntaxKind.StringLiteralExpression))
            .Where(l => string.Equals(l.Token.ValueText, template, StringComparison.Ordinal))
            .ToArray();

        Assert.Equal(Kinds.Length, literals.Length);
        Assert.DoesNotContain(tree.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);
    }

    [Fact(DisplayName = "[SEC][UC-024] a text that is no hostile text is refused as it is written, so the table has a row that must pass")]
    public void A_plain_text_row_is_the_control()
    {
        var run = Generate(Rows["plain"].Template);
        EndpointRuntimeHarness.AssertNoErrors("generator", run.Diagnostics);
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);

        Assert.Equal("Name is required", Refusal(assembly, Kinds[0]));
    }

    [Theory(DisplayName = "[SEC][UC-024] the error body the generator writes for a compile-time message is the bytes of the runtime escaper and parses as one object with the message as its only member")]
    [MemberData(nameof(RowNames))]
    public void The_generator_error_body_is_the_runtime_escaper(string name)
    {
        var text = Rows[name].Expected;

        var written = Neemle.ApiLite.Generator.ValidationResponse.ErrorBody(text);

        Assert.Equal(Neemle.ApiLite.ValidationResponse.ErrorBody(text), written);
        using var parsed = System.Text.Json.JsonDocument.Parse(written);
        var members = parsed.RootElement.EnumerateObject().ToArray();
        Assert.Equal("error", Assert.Single(members).Name);
        Assert.Equal(Replaced(text), members[0].Value.GetString());
    }

    private static string Replaced(string text)
    {
        var builder = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                builder.Append(text[i]).Append(text[i + 1]);
                i++;
            }
            else builder.Append(char.IsSurrogate(text[i]) ? '\uFFFD' : text[i]);
        }

        return builder.ToString();
    }
}
