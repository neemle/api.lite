using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-115 AC 12: the same values as REST bodies, MCP body arguments and REST route and query values, through the
// real binders, which trim, empty and rewrite none of them before the check.
[Trait("Layer", "Integration")]
public sealed class ValidationAsTypedBodyTests
{
    private const string Color = "Color must be one of: red, green";

    private const string Format = "Code is not in the expected format";

    [Theory(DisplayName = "[SEC][UC-025] a REST body value at its own bound reaches the action")]
    [InlineData("""{"top":1.1}""", 1.1f)]
    [InlineData("""{"bottom":0.7}""", 0.7f)]
    [InlineData("""{"big":16777217}""", 16777216f)]
    [InlineData("""{"least":9.070368868759527}""", "9.070368868759527")]
    [InlineData("""{"most":9.070368868759527}""", "9.070368868759527")]
    public async Task A_bound_in_its_own_digits_is_accepted(string body, object bound) =>
        Assert.Equal(
            (200, "ran:| " + Convert.ToString(bound, System.Globalization.CultureInfo.InvariantCulture)),
            await AsTypedFixture.Rest("body", body: body));

    [Theory(DisplayName = "[SEC][UC-025] a REST body value is judged as sent")]
    [InlineData("""{"color":" red "}""", Color)]
    [InlineData("""{"color":"Red"}""", Color)]
    [InlineData("""{"color":""}""", Color)]
    [InlineData("""{"code":""}""", Format)]
    [InlineData("""{"most":9.070368868759528}""", "Most must be at most 9.070368868759527")]
    public Task A_rest_body_value_is_refused(string body, string message) =>
        AsTypedFixture.Refuses(AsTypedFixture.Rest("body", body: body), message);

    [Theory(DisplayName = "[SEC][UC-025] an MCP body argument is judged as sent, as the REST body member is")]
    [InlineData("""{"color":" red "}""", Color)]
    [InlineData("""{"color":"RED"}""", Color)]
    [InlineData("""{"code":""}""", Format)]
    [InlineData("""{"top":1.1000000000000003}""", "Top must be at most 1.1")]
    public async Task A_body_argument_is_refused(string arguments, string message)
    {
        await AsTypedFixture.Refuses(AsTypedFixture.Tool("t.tag", arguments), message);
        await AsTypedFixture.Refuses(AsTypedFixture.Rest("tag", body: arguments), message);
    }

    [Fact(DisplayName = "[UC-025] exact values and the bound's own digits run the action on both surfaces")]
    public async Task Exact_body_values_run_the_action()
    {
        const string sent = """{"color":"red","code":"a","top":1.1}""";

        Assert.Equal((false, "ran:red|a"), await AsTypedFixture.Tool("t.tag", sent));
        Assert.Equal((200, "ran:red|a"), await AsTypedFixture.Rest("tag", body: sent));
    }

    [Theory(DisplayName = "[SEC][UC-025] a REST query value is judged as sent")]
    [InlineData("?mode=%20open%20")]
    [InlineData("?mode=OPEN")]
    [InlineData("?mode=")]
    public Task A_query_value_is_refused(string query) =>
        AsTypedFixture.Refuses(AsTypedFixture.Rest("set", query), "mode must be one of: open, closed");

    [Theory(DisplayName = "[SEC][UC-025] a REST route value is judged as sent")]
    [InlineData(" open ")]
    [InlineData("Open")]
    public Task A_route_value_is_refused(string mode) =>
        AsTypedFixture.Refuses(
            AsTypedFixture.Rest("route/{mode}", mode: mode), "mode must be one of: open, closed");

    [Fact(DisplayName = "[UC-025] the elements of a set reach the action as sent, on REST and on MCP")]
    public async Task Set_elements_are_not_rewritten()
    {
        Assert.Equal((200, "ran: a |B"), await AsTypedFixture.Rest("free", "?tag=%20a%20&tag=B"));
        Assert.Equal((false, "ran: a |B"), await AsTypedFixture.Tool("t.free", """{"tag":[" a ","B"]}"""));
        Assert.Equal((false, "ran: a "), await AsTypedFixture.Tool("t.free", """{"tag":" a "}"""));
    }

    [Theory(DisplayName = "[SEC][UC-025] a partial date on the query is a 400, never completed from the clock")]
    [InlineData("on", "?on=5/6", "query parameter 'on' must be a valid dateonly")]
    [InlineData("when", "?at=10:30", "query parameter 'at' must be a valid datetime")]
    [InlineData("day", "?day=5/6", "day must be a date in yyyy-MM-dd form")]
    [InlineData("stamp", "?at=10:30", "at must be an ISO-8601 date-time")]
    [InlineData("id", "?id=%207b3f2f0e-1111-4222-8333-444455556666", "id must be a UUID")]
    public Task A_partial_date_or_padded_uuid_is_refused(string path, string query, string message) =>
        AsTypedFixture.Refuses(AsTypedFixture.Rest(path, query), message);

    [Fact(DisplayName = "[SEC][UC-025] a partial date argument of a tool is refused and a full one is read")]
    public async Task A_tool_date_states_its_day()
    {
        var partial = await AsTypedFixture.Tool("t.when", """{"at":"10:30"}""");

        Assert.True(partial.Refused);
        Assert.StartsWith("at is not a date", partial.Text, StringComparison.Ordinal);
        Assert.Equal((false, "ran:2026-08-04"), await AsTypedFixture.Tool("t.when", """{"at":"2026-08-04"}"""));
    }

    [Theory(DisplayName = "[UC-025] a full date is read")]
    [InlineData("on", "?on=2026-08-04")]
    [InlineData("when", "?at=2026-08-04T10:00:00Z")]
    public async Task A_full_date_is_bound(string path, string query) =>
        Assert.Equal((200, "ran:2026-08-04"), await AsTypedFixture.Rest(path, query));

    private const string Id = "7b3f2f0e-1111-4222-8333-444455556666";

    [Theory(DisplayName = "[SEC][UC-025] a padded number, boolean, date or UUID on a query is a 400, never trimmed")]
    [InlineData("scalars", "?gid=%20" + Id, "query parameter 'gid' must be a valid guid")]
    [InlineData("scalars", "?flag=true%20", "query parameter 'flag' must be a valid bool")]
    [InlineData("scalars", "?n=%205", "query parameter 'n' must be a valid int")]
    [InlineData("scalars", "?n=5%00", "query parameter 'n' must be a valid int")]
    [InlineData("scalars", "?d=1.5%09", "query parameter 'd' must be a valid double")]
    [InlineData("more", "?big=%205", "query parameter 'big' must be a valid long")]
    [InlineData("more", "?money=1%20", "query parameter 'money' must be a valid decimal")]
    [InlineData("more", "?f=%201", "query parameter 'f' must be a valid float")]
    [InlineData("more", "?owner=%20" + Id, "query parameter 'owner' is required and must be a valid guid")]
    [InlineData("on", "?on=%202026-08-04", "query parameter 'on' must be a valid dateonly")]
    [InlineData("when", "?at=2026-08-04%20", "query parameter 'at' must be a valid datetime")]
    [InlineData("day", "?day=%202026-08-04", "day must be a date in yyyy-MM-dd form")]
    public Task A_padded_query_value_is_refused(string path, string query, string message) =>
        AsTypedFixture.Refuses(AsTypedFixture.Rest(path, query), message);

    [Theory(DisplayName = "[SEC][UC-025] a padded UUID or number on a route is a 400")]
    [InlineData("key/{mode}", " " + Id, "route parameter 'mode' must be a valid guid")]
    [InlineData("num/{mode}", "5 ", "route parameter 'mode' must be a valid int")]
    public Task A_padded_route_value_is_refused(string path, string sent, string message) =>
        AsTypedFixture.Refuses(AsTypedFixture.Rest(path, mode: sent), message);

    [Theory(DisplayName = "[SEC][UC-025] a padded number, date or UUID argument of a tool is a tool error")]
    [InlineData("t.scalars", "{\"gid\":\" " + Id + "\"}", "gid must be a UUID")]
    [InlineData("t.scalars", """{"n":" 5"}""", "n must be a whole number")]
    [InlineData("t.scalars", """{"d":"1.5\t"}""", "d must be a finite number")]
    [InlineData("t.when", """{"at":"2026-08-04 "}""", "at is not a date")]
    [InlineData("t.tag", """{"top":" 1"}""", "top must be a finite number")]
    public async Task A_padded_tool_argument_is_refused(string tool, string arguments, string start)
    {
        var answer = await AsTypedFixture.Tool(tool, arguments);

        Assert.True(answer.Refused);
        Assert.StartsWith(start, answer.Text, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "[UC-025] an unpadded value reaches the action as the number or UUID it writes")]
    [InlineData("scalars", "?gid=" + Id + "&flag=true&n=5&d=1.5", "ran: " + Id + " 1 5 1.5")]
    [InlineData("more", "?big=9007199254740993&money=1.50&f=1.5&owner=" + Id, "ran: 9007199254740993 1.50 1.5 " + Id)]
    public async Task A_bound_query_value_reaches_the_action(string path, string query, string seen) =>
        Assert.Equal((200, seen), await AsTypedFixture.Rest(path, query));

    [Fact(DisplayName = "[UC-025] a route value and a tool argument reach the action as the values they write")]
    public async Task A_bound_route_or_tool_value_reaches_the_action()
    {
        Assert.Equal((200, "ran: " + Id), await AsTypedFixture.Rest("key/{mode}", mode: Id));
        Assert.Equal((200, "ran: 5"), await AsTypedFixture.Rest("num/{mode}", mode: "5"));
        Assert.Equal(
            (false, "ran: " + Id + " 1 5 1.5"),
            await AsTypedFixture.Tool("t.scalars", "{\"gid\":\"" + Id + "\",\"flag\":true,\"n\":5,\"d\":1.5}"));
    }

    [Fact(DisplayName = "[SEC][UC-025] a padded number inside a REST body is a 400")]
    public Task A_padded_body_number_is_refused() =>
        AsTypedFixture.Refuses(AsTypedFixture.Rest("tag", body: """{"top":" 1"}"""), "invalid JSON body");
}
