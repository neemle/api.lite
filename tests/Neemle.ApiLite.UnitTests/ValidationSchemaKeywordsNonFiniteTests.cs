using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-115 AC 5: the renderer's own refusal of a bound that is no number of JSON. The rule reader already drops such a
// bound, so the rules here are built by hand.
[Trait("Layer", "Unit")]
public sealed class ValidationSchemaKeywordsNonFiniteTests
{
    private static string Render(string kind, string digits) => ValidationSchemaKeywords.Render(
        [new ValidationRule(kind, "V", "v", ["", "", "", digits, ""], "", "")], true, "3.1.0");

    [Theory(DisplayName = "[UC-026] a bound that is no number of JSON is left out by the renderer itself")]
    [InlineData("minimum", "NaN")]
    [InlineData("maximum", "NaN")]
    [InlineData("minimum", "-Infinity")]
    [InlineData("maximum", "Infinity")]
    public void A_non_finite_bound_is_left_out(string kind, string digits) => Assert.Equal("", Render(kind, digits));

    [Theory(DisplayName = "[UC-026] a finite bound of a rule built by hand is stated")]
    [InlineData("minimum", "1", ",\"minimum\":1")]
    [InlineData("maximum", "5", ",\"maximum\":5")]
    public void A_finite_bound_is_stated(string kind, string digits, string expected) =>
        Assert.Equal(expected, Render(kind, digits));
}
