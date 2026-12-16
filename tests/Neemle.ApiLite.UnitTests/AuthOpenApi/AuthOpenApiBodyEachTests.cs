using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class AuthOpenApiBodyEachTests
{
    private const string Types = "public record Node<T>(Node<List<T>> Next); "
        + "public record Pair<T>(Pair<Pair<T>> Next); public record Plain(string Name); "
        + "public record Holder(Node<int> Inner);";

    private static string Controller(params string[] actions) =>
        "namespace B { " + Types + " [ApiController(\"\")] public class C { " + string.Concat(actions) + " } }";

    private static string Act(string verb, string route, string name, string body) =>
        "[" + verb + "(\"" + route + "\")] public Task<IResult> " + name + "(" + body
        + " body) => Task.FromResult(Results.Ok()); ";

    private static string[] Reports(string source) =>
        [.. AuthOpenApiRuntime.Generate(source).Diagnostics.Where(d => d.Id == "APILITE066")
            .Select(d => d.GetMessage())];

    [Theory(DisplayName = "[UC-030] [APIL-131 F14] one APILITE066 for the body that has no end, naming that body, "
                          + "whether a good body comes before it or after it")]
    [InlineData(true)]
    [InlineData(false)]
    public void The_bad_body_is_named_in_either_order(bool badFirst)
    {
        var bad = Act("Post", "bad", "Bad", "Node<int>");
        var good = Act("Post", "good", "Good", "Plain");

        var message = Assert.Single(Reports(Controller(badFirst ? bad + good : good + bad)));

        Assert.Contains("'B.C.Bad(body)'", message);
        Assert.Contains("through 'Node.next'", message);
        Assert.DoesNotContain("Good", message);
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 F14] two bodies that have no end are two diagnostics, each naming its own "
                        + "member and type, once for each body")]
    public void Each_bad_body_is_reported()
    {
        var source = Controller(
            Act("Post", "one", "BadOne", "Node<int>"), Act("Post", "two", "BadTwo", "Pair<int>"),
            Act("Post", "three", "Good", "Plain"));

        var messages = Reports(source);

        Assert.Equal(2, messages.Length);
        Assert.Contains("'B.C.BadOne(body)'", messages[0]);
        Assert.Contains("through 'Node.next'", messages[0]);
        Assert.Contains("'B.Node<T>'", messages[0]);
        Assert.Contains("'B.C.BadTwo(body)'", messages[1]);
        Assert.Contains("through 'Pair.next'", messages[1]);
        Assert.Contains("'B.Pair<T>'", messages[1]);
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 F14] bodies that reach the same type that has no end are each reported: "
                        + "the type is walked once, and every body that reaches it is named")]
    public void Bodies_that_share_the_type_are_each_reported()
    {
        var source = Controller(
            Act("Post", "one", "BadOne", "Node<int>"), Act("Post", "two", "BadTwo", "Node<int>"),
            Act("Post", "three", "ViaHolder", "Holder"), Act("Post", "four", "Good", "Plain"));

        var messages = Reports(source);

        Assert.Equal(3, messages.Length);
        Assert.Contains("'B.C.BadOne(body)'", messages[0]);
        Assert.Contains("'B.C.BadTwo(body)'", messages[1]);
        Assert.Contains("'B.C.ViaHolder(body)'", messages[2]);
        Assert.All(messages, m => Assert.Contains("through 'Node.next'", m));
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 F14] a body with two places where the walk stops is reported once, at the "
                        + "first of them")]
    public void The_first_place_where_the_walk_stops_is_named()
    {
        var types = "public record Left<T>(Left<List<T>> L); public record Right<T>(Right<List<T>> R); "
            + "public record Both(Left<int> A, Right<int> B);";

        var message = Assert.Single(Reports(Controller(types + Act("Post", "two", "Two", "Both"))));

        Assert.Contains("'B.C.Two(body)'", message);
        Assert.Contains("through 'Left.l'", message);
        Assert.DoesNotContain("Right", message);
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 F14] an action with two verbs reports its body once, and two controllers "
                        + "of the same action name report one each")]
    public void A_body_is_reported_once_and_each_controller_reports_its_own()
    {
        var verbs = Act("Get", "one", "Bad", "Node<int>").Replace("[Get(\"one\")]", "[Get(\"one\")] [Post(\"one\")]");
        var second = "namespace B2 { [ApiController(\"\")] public class C { "
            + Act("Post", "x", "Bad", "B.Node<int>") + " } }";

        var messages = Reports(Controller(verbs) + second);

        Assert.Equal(2, messages.Length);
        Assert.Contains("'B.C.Bad(body)'", messages[0]);
        Assert.Contains("'B2.C.Bad(body)'", messages[1]);
    }
}
