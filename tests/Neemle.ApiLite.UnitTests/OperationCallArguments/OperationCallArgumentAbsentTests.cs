using Xunit;
using static Neemle.ApiLite.Tests.ArgumentRun;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class OperationCallArgumentAbsentTests
{
    [Theory(DisplayName = "[APIL-240 AC2] a required query value that is absent is BadRequest with REST's text")]
    [InlineData("QueriesController_Numbers", "i", "query parameter 'i' is required and must be a valid int")]
    [InlineData("QueriesController_Numbers", "l", "query parameter 'l' is required and must be a valid long")]
    [InlineData("QueriesController_Numbers", "d", "query parameter 'd' is required and must be a valid double")]
    [InlineData("QueriesController_Others", "g", "query parameter 'g' is required and must be a valid guid")]
    [InlineData("QueriesController_Others", "b", "query parameter 'b' is required and must be a valid bool")]
    [InlineData("QueriesController_Others", "s", "query parameter 's' is required")]
    [InlineData("QueriesController_Names", "ct", "query parameter 'ct' is required and must be a valid int")]
    [InlineData("LimitsController_Texts", "kind", "query parameter 'kind' is required")]
    public async Task An_absent_query_value(string action, string name, string text)
    {
        var request = ArgumentCases.Of(action).Without(name);

        var rest = await Rest(request);
        var call = await Call(request);

        Assert.Equal(CallStatus.BadRequest, call.Status);
        Assert.Equal(text, call.Text);
        Assert.Equal(rest.Text, call.Text);
        Assert.Empty(call.Log);
    }

    [Theory(DisplayName = "[APIL-240 AC2] an optional value that is absent reaches the action as it does on REST")]
    [InlineData("QueriesController_Optional", "i", "args null|'x'|['a','b']|" + ArgumentCases.Guid + "|False")]
    [InlineData("QueriesController_Optional", "s", "args 4|null|['a','b']|" + ArgumentCases.Guid + "|False")]
    [InlineData("QueriesController_Optional", "many", "args 4|'x'|[]|" + ArgumentCases.Guid + "|False")]
    [InlineData("QueriesController_Defaulted", "page", "args 01/02/2026|null")]
    [InlineData("RoutesController_Optional", "id", "args ''")]
    [InlineData("RoutesController_Maybe", "number", "args null")]
    [InlineData("RoutesController_Files", "path", "args ''")]
    [InlineData("RoutesController_Priced", "price", "args null")]
    public async Task An_absent_optional_value(string action, string name, string arguments)
    {
        var request = ArgumentCases.Of(action).Without(name);

        var rest = await Rest(request);
        var call = await Call(request);

        Assert.Equal(rest.Status, call.Status);
        Assert.Equal(rest.Text, call.Text);
        Assert.Equal(rest.Arguments, call.Arguments);
        Assert.Equal(arguments, call.Arguments);
    }

    [Theory(DisplayName = "[APIL-240 AC2] a route token with a default takes it when no value is sent, as REST's "
        + "routing gives it")]
    [InlineData("page", "7", "args 7|'uk'")]
    [InlineData("lang", "en", "args 2|'en'")]
    public async Task A_route_default(string name, string routed, string arguments)
    {
        var request = ArgumentCases.Of("RoutesController_Pages");

        var rest = await Rest(request.Set(name, routed));
        var call = await Call(request.Without(name));

        Assert.Equal(arguments, rest.Arguments);
        Assert.Equal(arguments, call.Arguments);
    }

    [Theory(DisplayName = "[APIL-240 AC2] a route token REST cannot be routed without is BadRequest when no value or "
        + "an empty one is sent")]
    [InlineData("RoutesController_Numbers", "i", "route parameter 'i' must be a valid int")]
    [InlineData("RoutesController_Others", "day", "route parameter 'day' must be a valid dateonly")]
    [InlineData("RoutesController_Others", "s", "route parameter 's' is required")]
    [InlineData("RoutesController_Named", "name", "route parameter 'name' is required")]
    [InlineData("RoutesController_Named", "tag", "route parameter 'tag' is required")]
    [InlineData("RoutesController_Kept", "path", "route parameter 'path' is required")]
    [InlineData("RoutesController_Loose", "id", "route parameter 'id' is required")]
    [InlineData("RoutesController_Loose", "error", "route parameter 'error' is required")]
    [InlineData("CallersController_Subject", "id", "route parameter 'id' must be a valid guid")]
    public async Task An_absent_route_value(string action, string name, string text)
    {
        var request = ArgumentCases.Of(action);

        foreach (var sent in new[] { request.Without(name), request.Set(name, "") })
        {
            var call = await Call(sent);

            Assert.Equal(CallStatus.BadRequest, call.Status);
            Assert.Equal(text, call.Text);
            Assert.Null(call.Arguments);
        }
    }
}
