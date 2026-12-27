using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-124 (APIL-72 L25): [ApiParam] on a route or query parameter is sugar for the rule model of the body attributes.
// The behaviour and the emitted statements are held by ApiParamGoldenBytesTests; here the conversion itself.
[Trait("Layer", "Unit")]
public sealed class ApiParamRuleSugarTests
{
    private const string Fixture = """
        using Neemle.ApiLite.Validation;
        namespace Sugar
        {
            public sealed class Body
            {
                [OneOf("a", "b")] public string? Set { get; set; }
                [MinLength(2)] public string? Shortest { get; set; }
                [MaxLength(4)] public string? Longest { get; set; }
                [Minimum(2)] public int Lowest { get; set; }
                [Maximum(4.5)] public double Highest { get; set; }
            }
        }
        """;

    private static readonly ApiParamDoc Nothing = new("d", [], null, null, null, null, null, null, null, false);

    private static readonly ApiParamDoc Everything = Nothing with
    {
        Values = ["a", "b"], MinLength = 2, MaxLength = 4, Minimum = 2, Maximum = 4.5,
    };

    private static ValidationRule FromAttribute(string member)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "Sugar", Fixture, GeneratorCompileHarness.PlatformReferences());
        var body = compilation.GetTypeByMetadataName("Sugar.Body")!;
        var property = Assert.IsAssignableFrom<IPropertySymbol>(Assert.Single(body.GetMembers(member)));
        return Assert.Single(ValidationRules.Read(property, true));
    }

    [Fact(DisplayName = "the five constraints become five rules in the order they are checked, named after the "
                        + "parameter")]
    public void The_constraints_become_rules_in_check_order()
    {
        var rules = ValidationRules.FromApiParam("p", Everything).ToArray();

        Assert.Equal(
            new[] { "oneOf", "minLength", "maxLength", "minimum", "maximum" }, rules.Select(r => r.Kind).ToArray());
        Assert.All(rules, r => Assert.Equal(("p", "p"), (r.Member, r.Wire)));
        Assert.All(rules, r => Assert.Equal(ValidationPresence.Plain, r.Presence));
    }

    [Fact(DisplayName = "a format, Single, a type-keyed vocabulary and a type of numbers give no rule")]
    public void Constraints_without_a_twin_give_no_rule()
    {
        var doc = Nothing with
        {
            Format = "uuid",
            Single = true,
            ValuesFrom = new ApiParamVocabulary("T", true, false, false, ["A"]),
            NumbersFrom = new ApiParamNumbers("N", []),
        };

        Assert.Empty(ValidationRules.FromApiParam("p", doc));
        Assert.Empty(ValidationRules.FromApiParam("p", Nothing));
    }

    [Theory(DisplayName = "a constraint and the body attribute of the same value are one rule: kind, default text, "
                          + "code and bound")]
    [InlineData("Set", 0)]
    [InlineData("Shortest", 1)]
    [InlineData("Longest", 2)]
    public void A_text_constraint_is_the_attributes_rule(string member, int at)
    {
        var sugar = ValidationRules.FromApiParam("p", Everything).ElementAt(at);
        var attribute = FromAttribute(member);

        Assert.Equal((attribute.Kind, attribute.Template, attribute.Code), (sugar.Kind, sugar.Template, sugar.Code));
        Assert.Equal(attribute.Args.ToArray(), sugar.Args.ToArray());
    }

    [Theory(DisplayName = "a numeric constraint and the body attribute of the same value are one rule with one bound "
                          + "text")]
    [InlineData("Lowest", 3)]
    [InlineData("Highest", 4)]
    public void A_numeric_constraint_is_the_attributes_rule(string member, int at)
    {
        var sugar = ValidationRules.FromApiParam("p", Everything).ElementAt(at);
        var attribute = FromAttribute(member);

        Assert.Equal((attribute.Kind, attribute.Template, attribute.Code), (sugar.Kind, sugar.Template, sugar.Code));
        // The bound as a message writes it, and inclusive; how a member of its type is compared is not a parameter's.
        Assert.Equal((attribute.Args[3], attribute.Args[4]), (sugar.Args[3], sugar.Args[4]));
    }
}
