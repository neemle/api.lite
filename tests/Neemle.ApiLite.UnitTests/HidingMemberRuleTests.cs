// Provenance: APIL-60, DEV round 3 (companion rows of PrivateHidingValidationAttackTests, FULL round 2, F7): a derived
// member hides a base property's rule only when the generated validator, which stands outside the type, would bind
// d.Name to it: a public member, or an internal one of the same assembly. A private or protected member is not seen
// from the validator, so d.Name still names the base property and its rule holds.
using System;
using System.Linq;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class HidingMemberRuleTests
{
    [Theory]
    [InlineData("private new int Name = 42;", true, 0)]
    [InlineData("private new int Name { get; set; }", true, 0)]
    [InlineData("protected new int Name = 42;", true, 0)]
    [InlineData("private protected new int Name = 42;", true, 0)]
    [InlineData("public new int Name { get; set; }", false, 0)]
    [InlineData("public new int Name = 42;", false, 1)]
    [InlineData("internal new int Name = 42;", false, 1)]
    [InlineData("public new static int Name = 42;", false, 1)]
    [InlineData("public new void Name() { }", false, 1)]
    [InlineData("public override string? Name { get; set; }", true, 0)]
    public void A_base_rule_holds_unless_the_derived_member_is_one_the_validator_sees(
        string member, bool rule, int reports)
    {
        var verb = member.Contains("override", StringComparison.Ordinal) ? "virtual" : "";
        var compilation = GeneratorCompileHarness.Compile("HidingMember", $$"""
            using System;
            using System.Threading.Tasks;
            using Neemle.ApiLite;
            using Neemle.ApiLite.Validation;
            namespace Probe;
            public class Base { [Required] public {{verb}} string? Name { get; set; } }
            public sealed class Payload : Base
            {
                {{member}}
                [Required] public Guid Id { get; set; }
            }
            [ApiController("probe")]
            public sealed class Controller
            {
                [Post("")]
                public Task<Outcome<int>> Create(Payload body) => Task.FromResult(Outcome<int>.Ok(1));
            }
            """, GeneratorCompileHarness.PlatformReferences());
        Assert.Empty(compilation.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error && d.Id != "CS0414")
            .Select(d => d.ToString()));

        var run = GeneratorCompileHarness.Run(compilation, new ApiGenerator(), new ValidationGenerator());

        Assert.All(run.Result.Results, r => Assert.Null(r.Exception));
        Assert.Empty(run.Output.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .Select(d => d.ToString()));
        var overload = Overload(run.Text("ApiLite.Validators.g.cs"), "Probe.Payload");
        Assert.Equal(rule, overload.Contains("Name is required", StringComparison.Ordinal));
        Assert.Contains("Id is required", overload, StringComparison.Ordinal);
        Assert.Equal(reports, run.Diagnostics.Count(d => d.Id == "APILITE032"));
    }

    // The overload for Payload alone: the Base type has a validator of its own that says "Name is required".
    private static string Overload(string validators, string type)
    {
        var start = validators.IndexOf("Validate(global::" + type + " d)", StringComparison.Ordinal);
        Assert.True(start >= 0, "no validator for " + type + ":\n" + validators);
        var rest = validators[start..];
        return rest[..rest.IndexOf("return null", StringComparison.Ordinal)];
    }
}
