using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class RequiredBodyRunTests
{
    private const string Tools = """
        public sealed record Row(string Sku);

        public sealed record Crate(List<Row> Rows);

        public sealed record Parcel(
            [property: Neemle.ApiLite.Validation.MinLength(2)] string Name, List<string> Tags, List<Crate> Crates,
            List<string>? Notes = null);

        public static class Kept
        {
            public static string Text = "";
        }

        [Authorize]
        public class ParcelTools
        {
            [McpTool("p.take", Description = "d", Mask = "Masked", {TOOL})]
            public Task<Outcome<Thing>> Take(Parcel parcel)
            {
                Kept.Text = string.Join("|", parcel.Tags) + "/" + string.Join("|", parcel.Notes ?? []);
                return Act.Run();
            }

            [McpTool("p.tag", Description = "d", Mask = "Masked", {TOOL})]
            public Task<Outcome<Thing>> Tag(List<string>? labels = null)
            {
                Kept.Text = string.Join("|", labels ?? []);
                return Act.Run();
            }
        }
        """;

    private static readonly Lazy<ModelMcpRun.Built> Shared = new(() => ModelMcpRun.Compile(
        ModelMcpRun.Free(Tools.Replace("{TOOL}", ModelMcpRun.Tool, StringComparison.Ordinal)), true,
        new ValidationGenerator()));

    private static (McpSecurityHarness.Answer Answer, int Ran) Call(string arguments, string tool = "p.take")
    {
        var session = new ModelMcpRun.Session(Shared.Value);
        session.Ran = 0;
        var answer = session.Call(tool, arguments);
        return (answer, session.Ran);
    }

    private static object? KeptText() =>
        Shared.Value.Assembly.GetType("Mm.Kept")!.GetField("Text")!.GetValue(null);

    [Theory(DisplayName = "[SEC][APIL-212] the strings of a body list, nullable or not, reach the action as sent")]
    [InlineData("""{"name":"ab","tags":[" a "],"crates":[],"notes":[" b "]}""")]
    [InlineData("""{"name":"ab","tags":" a ","crates":[],"notes":" b "}""")]
    public void Body_strings_are_kept_as_sent(string arguments)
    {
        var (answer, ran) = Call(arguments);

        Assert.Equal((false, 1), (answer.IsError, ran));
        Assert.Equal(" a / b ", KeptText());
    }

    [Theory(DisplayName = "[SEC][APIL-212] a nullable body list still refuses no values and a blank one")]
    [InlineData("""{"name":"ab","tags":[],"crates":[],"notes":[]}""", null)]
    [InlineData("""{"name":"ab","tags":[],"crates":[],"notes":[" "]}""", "notes must not contain blank values.")]
    public void A_nullable_list_still_refuses(string arguments, string? message)
    {
        var (answer, ran) = Call(arguments);

        Assert.Equal((true, message ?? McpArgs.EmptySetArgumentMessage("notes"), 0), (answer.IsError, answer.Text, ran));
    }

    [Fact(DisplayName = "[APIL-212 AC17] a body that breaks a rule and leaves a list out answers the rule")]
    public void The_rule_answers_before_the_missing_list()
    {
        var (answer, ran) = Call("""{"name":"a"}""");

        IdentifierRefusalTests.AssertInvalid(answer, "Name must be at least 2 characters");
        Assert.Equal(0, ran);
    }

    [Theory(DisplayName = "[SEC][APIL-212] the strings of a set parameter reach the action as sent")]
    [InlineData("""{"labels":" a "}""", " a ")]
    [InlineData("""{"labels":["a","b "]}""", "a|b ")]
    public void A_set_parameter_is_kept_as_sent(string arguments, string kept)
    {
        var (answer, ran) = Call(arguments, "p.tag");

        Assert.Equal((false, 1), (answer.IsError, ran));
        Assert.Equal(kept, KeptText());
    }

    private const string NoRows =
        "crates[0] has no readable 'rows': it must be present and an array of objects. The whole call was refused "
        + "and nothing was written — a member the element's own shape declares as required is refused rather than "
        + "defaulted, because a value this server invented is indistinguishable from one the caller sent.";

    private const string NullElement =
        ". The whole call was refused and nothing was written: an element this server cannot read is rejected "
        + "rather than skipped, because a skipped element is indistinguishable from one that was never sent, and "
        + "the caller would be told a list was imported that is shorter than the one they gave.";

    [Theory(DisplayName = "[SEC][APIL-212 AC17] a list of records left out or null inside the body is refused and the "
                          + "action does not run")]
    [InlineData("""{"name":"ab","tags":[],"crates":[{}]}""", NoRows)]
    [InlineData("""{"name":"ab","tags":[],"crates":[{"rows":null}]}""", NoRows)]
    [InlineData("""{"name":"ab","tags":[],"crates":[null]}""",
        "crates[0] is a null, and every element of crates must be an object" + NullElement)]
    [InlineData("""{"name":"ab","tags":[],"crates":[{"rows":[null]}]}""",
        "crates[0].rows[0] is a null, and every element of crates[0].rows must be an object" + NullElement)]
    public void A_nested_list_left_out_is_refused(string arguments, string message)
    {
        var (answer, ran) = Call(arguments);

        IdentifierRefusalTests.AssertInvalid(answer, message);
        Assert.Equal(0, ran);
    }
}
