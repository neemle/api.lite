using System.Reflection;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-115 AC 15: a method that is both an endpoint and a tool holds its [ApiParam] constraints on both, with one text.
[Trait("Layer", "Integration")]
public sealed class McpParameterCheckTests
{
    private const string Uuid = "7b3f2f0e-1111-4222-8333-444455556666";

    [Theory(DisplayName = "[SEC][UC-009] each constraint kind refuses on the endpoint and on the tool with one text")]
    [InlineData("set", "?mode=nope", "t.set", """{"mode":"nope"}""", "mode must be one of: open, closed")]
    [InlineData("text", "?value=a", "t.text", """{"value":"a"}""", "value must be at least 2 characters")]
    [InlineData("text", "?value=abcd", "t.text", """{"value":"abcd"}""", "value must be at most 3 characters")]
    [InlineData("count", "?count=1", "t.count", """{"count":1}""", "count must be at least 2")]
    [InlineData("count", "?count=5", "t.count", """{"count":5}""", "count must be at most 4")]
    [InlineData("ratio", "?ratio=1.2", "t.ratio", """{"ratio":1.2}""", "ratio must be at most 1.1")]
    [InlineData("ratio", "?ratio=1", "t.ratio", """{"ratio":1}""", "ratio must be at least 1.1")]
    [InlineData("id", "?id=nope", "t.id", """{"id":"nope"}""", "id must be a UUID")]
    [InlineData("id", "?id=" + Uuid + "%20", "t.id", "{\"id\":\"" + Uuid + " \"}", "id must be a UUID")]
    [InlineData("day", "?day=5/6", "t.day", """{"day":"5/6"}""", "day must be a date in yyyy-MM-dd form")]
    [InlineData("stamp", "?at=soon", "t.stamp", """{"at":"soon"}""", "at must be an ISO-8601 date-time")]
    [InlineData("one", "?tag=c", "t.one", """{"tag":["c"]}""", "tag must be one of: a, b")]
    [InlineData("lengths", "?tag=abcd", "t.lengths", """{"tag":["a","abcd"]}""", "tag must be at most 3 characters")]
    public async Task Both_surfaces_refuse_alike(
        string path, string query, string tool, string arguments, string message)
    {
        await AsTypedFixture.Refuses(AsTypedFixture.Rest(path, query), message);
        await AsTypedFixture.Refuses(AsTypedFixture.Tool(tool, arguments), message);
    }

    [Theory(DisplayName = "[SEC][UC-009] a value inside its constraint runs the action on both surfaces")]
    [InlineData("set", "?mode=closed", "t.set", """{"mode":"closed"}""")]
    [InlineData("text", "?value=ab", "t.text", """{"value":"ab"}""")]
    [InlineData("count", "?count=2", "t.count", """{"count":2}""")]
    [InlineData("ratio", "?ratio=1.1", "t.ratio", """{"ratio":1.1}""")]
    [InlineData("id", "?id=" + Uuid, "t.id", "{\"id\":\"" + Uuid + "\"}")]
    [InlineData("day", "?day=2026-08-04", "t.day", """{"day":"2026-08-04"}""")]
    [InlineData("stamp", "?at=2026-08-04T10:00:00Z", "t.stamp", """{"at":"2026-08-04T10:00:00Z"}""")]
    [InlineData("one", "?tag=a", "t.one", """{"tag":["a"]}""")]
    [InlineData("lengths", "?tag=a&tag=abc", "t.lengths", """{"tag":["a","abc"]}""")]
    public async Task Both_surfaces_accept_alike(string path, string query, string tool, string arguments)
    {
        var rest = await AsTypedFixture.Rest(path, query);
        var called = await AsTypedFixture.Tool(tool, arguments);

        Assert.Equal((200, false), (rest.Status, called.Refused));
        Assert.Equal(rest.Text, called.Text);
    }

    [Fact(DisplayName = "[SEC][UC-009] Single refuses a second element of the tool's array with the endpoint's text")]
    public async Task Single_is_one_element()
    {
        await AsTypedFixture.Refuses(AsTypedFixture.Rest("one", "?tag=a&tag=b"), ApiParams.Repeated("tag"));
        await AsTypedFixture.Refuses(
            AsTypedFixture.Tool("t.one", """{"tag":["a","b"]}"""), ApiParams.Repeated("tag"));
    }

    [Theory(DisplayName = "[SEC][UC-009] an alias is held to the constraint and the text names the parameter")]
    [InlineData("""{"sort":"z"}""")]
    [InlineData("""{"kind":"z"}""")]
    public Task An_alias_is_checked(string arguments) =>
        AsTypedFixture.Refuses(AsTypedFixture.Tool("t.alias", arguments), "kind must be one of: a");

    [Theory(DisplayName = "[UC-009] an argument that was not sent is not checked, and the empty string is")]
    [InlineData("t.set")]
    [InlineData("t.id")]
    [InlineData("t.one")]
    [InlineData("t.lengths")]
    public async Task An_absent_argument_is_not_checked(string tool) =>
        Assert.False((await AsTypedFixture.Tool(tool, "{}")).Refused);

    [Theory(DisplayName = "[SEC][UC-009] the empty string is checked on the tool")]
    [InlineData("t.set", """{"mode":""}""", "mode must be one of: open, closed")]
    [InlineData("t.id", """{"id":""}""", "id must be a UUID")]
    public Task The_empty_string_is_checked(string tool, string arguments, string message) =>
        AsTypedFixture.Refuses(AsTypedFixture.Tool(tool, arguments), message);

    [Fact(DisplayName = "[SEC][UC-009] a caller the tool does not admit, or does not authenticate, learns no "
                        + "constraint")]
    public async Task A_refused_caller_gets_no_constraint_text()
    {
        var admission = new SecCountingAdmission(false);

        var unadmitted = await AsTypedFixture.Tool("t.gated", """{"mode":"z"}""", admission);
        var anonymous = await AsTypedFixture.Tool("t.gated", """{"mode":"z"}""", user: Guid.Empty);
        var admitted = await AsTypedFixture.Tool("t.gated", """{"mode":"z"}""");

        Assert.Equal(1, admission.Asked);
        Assert.True(unadmitted.Refused);
        Assert.DoesNotContain("must be", unadmitted.Text, StringComparison.Ordinal);
        Assert.Equal((true, "Unauthorized"), anonymous);
        Assert.Equal((true, "mode must be one of: a"), admitted);
    }

    [Fact(DisplayName = "[SEC][UC-009] a constraint on a route parameter holds on the endpoint and on the tool")]
    public async Task A_route_parameter_is_checked()
    {
        await AsTypedFixture.Refuses(AsTypedFixture.Rest("at/{mode}", mode: "z"), "mode must be one of: a");
        await AsTypedFixture.Refuses(AsTypedFixture.Tool("t.at", """{"mode":"z"}"""), "mode must be one of: a");
        Assert.Equal((false, "ran:a"), await AsTypedFixture.Tool("t.at", """{"mode":"a"}"""));
    }

    [Theory(DisplayName = "[SEC][UC-009] a tool's constraint refusal is a validation tool error")]
    [InlineData("t.set", """{"mode":"z"}""")]
    [InlineData("t.count", """{"count":5}""")]
    [InlineData("t.at", """{"mode":"z"}""")]
    public async Task A_refusal_is_a_validation_error(string tool, string arguments)
    {
        var result = await Dispatch(tool, arguments, new EndpointRuntimeHarness.StubAuthorizer(true));

        Assert.Equal("validation", result.GetProperty("structuredContent").GetProperty("kind").GetString());
    }

    [Fact(DisplayName = "[SEC][UC-009] the permission is asked before the constraint, so a caller without it learns "
                        + "none")]
    public async Task The_permission_comes_first()
    {
        var denied = new EndpointRuntimeHarness.RecordingAuthorizer(false);

        var refused = await Dispatch("t.permitted", """{"mode":"z"}""", denied);
        var granted = await Dispatch("t.permitted", """{"mode":"z"}""", new EndpointRuntimeHarness.StubAuthorizer(true));

        Assert.Single(denied.Calls);
        Assert.True(refused.GetProperty("isError").GetBoolean());
        Assert.DoesNotContain("must be", refused.GetRawText(), StringComparison.Ordinal);
        Assert.Contains("mode must be one of: a", granted.GetRawText(), StringComparison.Ordinal);
    }

    // The tool result as the host answers it, with the structured content the shared fixture drops.
    private static async Task<JsonElement> Dispatch(string tool, string arguments, IAuthorizer authorizer)
    {
        var collection = EndpointRuntimeHarness.BaseServices(null);
        collection.AddSingleton(authorizer);
        await using var services = collection.BuildServiceProvider();
        var host = Activator.CreateInstance(AsTypedFixture.Built.Value.GetType("Typed.TypedMcp")!)!;
        var dispatch = host.GetType().GetMethod("GeneratedTool", BindingFlags.NonPublic | BindingFlags.Instance)!;
        using var parsed = JsonDocument.Parse(arguments);
        var answer = await (Task<string>)dispatch.Invoke(
            host,
            [
                tool, services, new McpCaller(AsTypedFixture.Caller.ToString()), "1", AsTypedFixture.Caller,
                parsed.RootElement,
            ])!;
        using var document = JsonDocument.Parse(answer);
        return document.RootElement.GetProperty("result").Clone();
    }
}
