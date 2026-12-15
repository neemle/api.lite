using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-9, TL round 1 and QA round 2: a body shape of an MCP tool whose rules cannot be checked is not called and is
// reported at the parameter: with APILITE030, as a REST body is, when its type gets no validator (generic, or declared
// in a referenced assembly), and with APILITE033, its own text, when a rule is on a property the tool does not bind.
// A shape with no rule is silent.
[Trait("Layer", "Unit")]
public sealed class McpBodyValidationReportTests
{
    private const string Contracts = """
        namespace Contracts
        {
            public sealed record Item([property: Neemle.ApiLite.Validation.Required] string Name);
            public class LibBase { [Neemle.ApiLite.Validation.Required] public string? Note { get; init; } }
            public class LibUnruled { public string? Note { get; init; } }
            public class LibUnruledVirtual { public virtual string? Note { get; init; } }
            public class LibVirtual { [Neemle.ApiLite.Validation.Required] public virtual string? Note { get; init; } }
        }
        """;

    private static string Source(string parameter, string second = "") => $$"""
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace FxReport
        {
            public sealed record Noted(string Title) { [Required] public string? Note { get; init; } }
            public sealed record Boxed<T>([property: Required] string Name);
            public sealed record Plain(string? Title);
            public sealed record Based(string Title) : Contracts.LibBase;
            public sealed record ShadowRuled(string Title) : Contracts.LibUnruled
            {
                [Required] public new string? Note { get; init; }
            }
            public sealed record OverrideRuled(string Title) : Contracts.LibUnruledVirtual
            {
                [Required] public override string? Note { get; init; }
            }
            public sealed record HiddenNew(string Title) : Contracts.LibBase
            {
                [Required] public new string? Note { get; init; }
            }
            public class OwnMid : Contracts.LibBase { [Required] public new string? Note { get; init; } }
            public sealed record Redeclared(string Title) : OwnMid;
            public sealed record BothRuled(string Title) : Contracts.LibVirtual
            {
                [Required] public override string? Note { get; init; }
            }
            public sealed record Overrides(string Title) : Contracts.LibVirtual
            {
                public override string? Note { get; init; }
            }
            public sealed record Mixed([property: Required] string Title)
            {
                [Required] public string? Note { get; init; }
            }
            public sealed record Lower(string name) { [Required] public string Name { get; init; } = ""; }
            public sealed class Thing { public string Seen { get; set; } = ""; }
            public static class ThingView { public static string Render(Thing thing) => thing.Seen; }
            [System.Text.Json.Serialization.JsonSerializable(typeof(Thing))] public sealed class ThingJson { }
            public sealed class ReportController
            {
                [McpTool("report.one", Description = "d", Mask = "Thing not found or access denied",
                    View = typeof(ThingView), Serialized = typeof(ThingJson))]
                public Task<Outcome<Thing>> One({{parameter}}) =>
                    Task.FromResult(Outcome<Thing>.Ok(new Thing { Seen = "ran" }));
                {{second}}
            }
            [McpToolHost]
            public partial class FixtureHost
            {
                public FixtureHost() { }
                public Task Audit(
                    Pat pat, Guid tenantId, Guid scopeId, string entityType, Guid entityId, string action) =>
                    Task.CompletedTask;
                private sealed record Arg(
                    string Name, string Type, bool Required, string? Hint = null, bool AcceptsBareString = false);
                private static readonly (string Name, string Desc, Arg[] Args)[] Tools =
                {
                    ("other.tool", "a tool this fixture does not generate", [new Arg("id", "string", true)]),
                };
            }
        }
        """;

    private sealed record Built(Diagnostic[] Reports, string Text, string Source);

    private const string SecondTool = """
        [McpTool("report.two", Description = "d", Mask = "Thing not found or access denied",
            View = typeof(ThingView), Serialized = typeof(ThingJson))]
        public Task<Outcome<Thing>> Two(Mixed other) =>
            Task.FromResult(Outcome<Thing>.Ok(new Thing { Seen = "ran" }));
        """;

    private static Built Generate(string parameter, bool referenced = false, string second = "")
    {
        var references = GeneratorCompileHarness.ShippedReferences().ToList();
        if (referenced) references.Add(MetadataReference.CreateFromImage(ContractsImage()));
        var source = Source(parameter, second);
        var compilation = GeneratorCompileHarness.Compile("McpReport", source, references);
        var (output, diagnostics, _) = GeneratorCompileHarness.Run(
            compilation, new McpToolGenerator(), new ValidationGenerator());
        Assert.DoesNotContain(diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        var text = string.Concat(output.SyntaxTrees.Select(t => t.ToString())
            .Where(t => !t.Contains("static class GeneratedValidation", StringComparison.Ordinal)));
        return new Built([.. diagnostics.Where(d => d.Id is "APILITE030" or "APILITE033")], text, source);
    }

    private static byte[] ContractsImage()
    {
        var compilation = GeneratorCompileHarness.Compile(
            "McpReportContracts", Contracts, GeneratorCompileHarness.ShippedReferences());
        using var image = new MemoryStream();
        Assert.True(compilation.Emit(image).Success);
        return image.ToArray();
    }

    [Fact(DisplayName = "a rule on a property the tool does not bind is reported at the parameter, naming the "
                        + "property, and the wrapper makes no validator call")]
    public void A_rule_on_a_member_the_tool_does_not_bind_is_reported()
    {
        var built = Generate("Noted body");

        var report = Assert.Single(built.Reports);
        Assert.Equal("APILITE033", report.Id);
        Assert.Equal("body", report.Location.SourceTree!.ToString()
            .Substring(report.Location.SourceSpan.Start, report.Location.SourceSpan.Length).Split(' ')[^1]);
        var message = report.GetMessage();
        Assert.Contains("none of the rules on 'Note' is checked", message, StringComparison.Ordinal);
        Assert.Contains("'Note' is a member the tool never sets", message, StringComparison.Ordinal);
        Assert.Contains("constructor parameter", message, StringComparison.Ordinal);
        Assert.Contains("'tools/call report.one'", message, StringComparison.Ordinal);
        // The type has a validator: the shared text for a type that gets none does not apply.
        Assert.DoesNotContain("no validator is generated", message, StringComparison.Ordinal);
        Assert.DoesNotContain("non-generic", message, StringComparison.Ordinal);
        Assert.DoesNotContain("GeneratedValidation", built.Text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][APIL-199] a rule on a property inherited from a referenced base names that base and "
                        + "its assembly and a remedy that builds; an own property does not")]
    public void A_rule_inherited_from_a_referenced_base_names_its_assembly()
    {
        var inherited = Assert.Single(Generate("Based body", referenced: true).Reports);
        var own = Assert.Single(Generate("Noted body").Reports);

        Assert.Equal("APILITE033", inherited.Id);
        Assert.Contains("'Note' is inherited from 'Contracts.LibBase' (assembly McpReportContracts_",
            inherited.GetMessage(), StringComparison.Ordinal);
        Assert.EndsWith("or use a body type that does not inherit it", inherited.GetMessage(),
            StringComparison.Ordinal);
        Assert.DoesNotContain("inherited from", own.GetMessage(), StringComparison.Ordinal);
        Assert.Empty(Generate("Plain body", referenced: true).Reports);
    }

    [Fact(DisplayName = "[SEC][APIL-199] a rule that stays in a referenced base while an own record overrides the "
                        + "property still names that base")]
    public void An_overridden_inherited_rule_still_names_the_base()
    {
        var report = Assert.Single(Generate("Overrides body", referenced: true).Reports);

        Assert.Contains("'Note' is inherited from 'Contracts.LibVirtual' (assembly McpReportContracts_",
            report.GetMessage(), StringComparison.Ordinal);
    }

    [Theory(DisplayName = "[SEC][APIL-199] a rule on an own declaration is never blamed on a referenced base: the "
                          + "first declaration in the chain that carries a rule decides")]
    [InlineData("ShadowRuled body")]
    [InlineData("OverrideRuled body")]
    [InlineData("HiddenNew body")]
    [InlineData("Redeclared body")]
    [InlineData("BothRuled body")]
    public void An_own_rule_is_not_blamed_on_a_referenced_base(string parameter)
    {
        var report = Assert.Single(Generate(parameter, referenced: true).Reports);

        Assert.Equal("APILITE033", report.Id);
        Assert.Contains("'Note' is a member the tool never sets", report.GetMessage(), StringComparison.Ordinal);
        Assert.DoesNotContain("inherited from", report.GetMessage(), StringComparison.Ordinal);
        Assert.DoesNotContain("fix assembly", report.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][APIL-199] rules inherited from two referenced assemblies name both, in order")]
    public void Rules_inherited_from_two_assemblies_name_both()
    {
        const string deeper = "namespace Deeper { public class LibDeeper : Contracts.LibBase "
            + "{ [Neemle.ApiLite.Validation.Required] public string? Other { get; init; } } }";
        var first = GeneratorCompileHarness.Compile(
            "McpReportAsmB", Contracts, GeneratorCompileHarness.ShippedReferences(), uniqueName: false);
        var second = GeneratorCompileHarness.Compile(
            "McpReportAsmA", deeper, [.. GeneratorCompileHarness.ShippedReferences(), first.ToMetadataReference()],
            uniqueName: false);
        var shape = "namespace FxTwo { public sealed record Twice(string Title) : Deeper.LibDeeper; }";
        var compilation = GeneratorCompileHarness.Compile(
            "McpTwo", Source("FxTwo.Twice body").Replace("namespace FxReport", shape + "\nnamespace FxReport"),
            [.. GeneratorCompileHarness.ShippedReferences(), first.ToMetadataReference(),
                second.ToMetadataReference()]);

        var run = GeneratorCompileHarness.Run(compilation, new McpToolGenerator(), new ValidationGenerator());

        var report = Assert.Single(run.Diagnostics, d => d.Id == "APILITE033").GetMessage();
        Assert.EndsWith(": fix assembly McpReportAsmA and McpReportAsmB, or use a body type that does not inherit it",
            report, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a generic shape with rules is reported at the parameter and gets no validator call")]
    public void A_generic_shape_with_rules_is_reported()
    {
        var built = Generate("Boxed<int> body");

        var report = Assert.Single(built.Reports);
        Assert.Equal("APILITE030", report.Id);
        Assert.Contains("no validator is generated for it", report.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("it is generic", report.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("has type 'FxReport.Boxed<int>'", report.GetMessage(), StringComparison.Ordinal);
        Assert.DoesNotContain("GeneratedValidation", built.Text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a shape declared in a referenced assembly is reported at the parameter")]
    public void A_referenced_shape_with_rules_is_reported()
    {
        var built = Generate("Contracts.Item body", referenced: true);

        var report = Assert.Single(built.Reports);
        Assert.Equal("APILITE030", report.Id);
        Assert.Contains("it is declared in a referenced assembly", report.GetMessage(), StringComparison.Ordinal);
        Assert.DoesNotContain("GeneratedValidation", built.Text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a shape with no rule is not reported and gets no call")]
    public void A_shape_with_no_rule_is_silent()
    {
        var built = Generate("Plain body");

        Assert.Empty(built.Reports);
        Assert.DoesNotContain("GeneratedValidation", built.Text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a rule on a bound and one on an unbound member: one report naming every rule left unchecked "
                        + "and the member never set")]
    public void A_mixed_shape_names_the_bound_rule_too()
    {
        var built = Generate("Mixed body");

        var report = Assert.Single(built.Reports);
        Assert.Equal("APILITE033", report.Id);
        var message = report.GetMessage();
        Assert.Contains("none of the rules on 'Title', 'Note' is checked", message, StringComparison.Ordinal);
        Assert.Contains("'Note' is a member the tool never sets", message, StringComparison.Ordinal);
        Assert.DoesNotContain("GeneratedValidation", built.Text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the same shape in two tools is reported once at each parameter")]
    public void The_same_shape_in_two_tools_is_reported_at_two_parameters()
    {
        var built = Generate("Mixed body", second: SecondTool);

        Assert.Equal(2, built.Reports.Length);
        Assert.Equal(2, built.Reports.Select(r => r.Location.GetLineSpan().StartLinePosition).Distinct().Count());
        var messages = built.Reports.Select(r => r.GetMessage()).ToList();
        Assert.Contains(messages, m => m.Contains("'tools/call report.one'", StringComparison.Ordinal));
        Assert.Contains(messages, m => m.Contains("'tools/call report.two'", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "a rule on Name does not count as bound by a constructor parameter called name: the property "
                        + "the parameter makes is name")]
    public void A_property_that_differs_only_in_case_is_not_bound()
    {
        var built = Generate("Lower body");

        var report = Assert.Single(built.Reports);
        Assert.Equal("APILITE033", report.Id);
        Assert.Contains("'Name' is a member the tool never sets", report.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a tool the generator cannot emit reports no 'not checked' warning for its body shape")]
    public void A_refused_tool_reports_no_unchecked_warning()
    {
        var source = Source("Noted body, System.Text.StringBuilder unbindable");
        var compilation = GeneratorCompileHarness.Compile(
            "McpReportRefused", source, GeneratorCompileHarness.ShippedReferences());

        var (_, diagnostics, _) = GeneratorCompileHarness.Run(
            compilation, new McpToolGenerator(), new ValidationGenerator());

        Assert.Contains(diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.DoesNotContain(diagnostics, d => d.Id is "APILITE030" or "APILITE033");
    }
}
