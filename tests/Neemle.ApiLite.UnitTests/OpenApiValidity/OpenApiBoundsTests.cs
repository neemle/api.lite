using Xunit;

namespace Neemle.ApiLite.Tests.OpenApiValidity;

[Trait("Layer", "Unit")]
public sealed class OpenApiBoundsTests
{
    [Fact(DisplayName = "[UC-030] the validator states what it checks and does not check, and every rule cites 3.0.3")]
    public void The_scope_is_stated_and_every_rule_cites_its_section()
    {
        Assert.NotEmpty(OpenApiRules.Checked);
        Assert.Contains(OpenApiRules.NotChecked, line => line.StartsWith("this is not a full OpenAPI 3.0.3 validator"));
        Assert.All(OpenApiRules.All, rule =>
            Assert.Matches(@"^OpenAPI 3\.0\.3 4\.(2|7\.\d+) [A-Z]", OpenApiRules.Section(rule)));
    }

    [Fact(DisplayName = "[UC-030] a defect in a part the validator does not check (a Schema Object) is not reported")]
    public void A_part_outside_the_bounds_is_not_judged()
    {
        var json = OpenApiDocs.Doc("{\"schemas\":{\"Thing\":{\"type\":\"bogus\",\"minimum\":\"x\"}}}");

        var validation = OpenApiValidator.Validate(json);

        Assert.True(validation.IsValid, string.Join(" | ", validation.Errors));
    }
}
