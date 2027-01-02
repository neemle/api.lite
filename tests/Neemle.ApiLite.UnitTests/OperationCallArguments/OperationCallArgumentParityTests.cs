using Xunit;
using static Neemle.ApiLite.Tests.ArgumentRun;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class OperationCallArgumentParityTests
{
    [Theory(DisplayName = "[APIL-240 AC1] a valid request gives the action the same values on the call as on REST")]
    [InlineData("RoutesController_Numbers")]
    [InlineData("RoutesController_Others")]
    [InlineData("RoutesController_Named")]
    [InlineData("RoutesController_Optional")]
    [InlineData("RoutesController_Maybe")]
    [InlineData("RoutesController_Files")]
    [InlineData("RoutesController_Pages")]
    [InlineData("RoutesController_Kept")]
    [InlineData("RoutesController_Priced")]
    [InlineData("RoutesController_Loose")]
    [InlineData("QueriesController_Numbers")]
    [InlineData("QueriesController_Others")]
    [InlineData("QueriesController_Optional")]
    [InlineData("QueriesController_Later")]
    [InlineData("QueriesController_Defaulted")]
    [InlineData("QueriesController_Names")]
    [InlineData("LimitsController_Numbers")]
    [InlineData("LimitsController_Texts")]
    [InlineData("LimitsController_Many")]
    [InlineData("LimitsController_Ranged")]
    public async Task A_valid_request_is_taken(string action)
    {
        var request = ArgumentCases.Of(action);

        var rest = await Rest(request);
        var call = await Call(request);

        Assert.Equal(CallStatus.Ok, rest.Status);
        Assert.Equal(CallStatus.Ok, call.Status);
        Assert.Null(call.Text);
        Assert.NotNull(call.Arguments);
        Assert.Equal(rest.Arguments, call.Arguments);
    }

    [Theory(DisplayName = "[APIL-240 AC1] a value REST's parser refuses is refused by the call with the same text")]
    [InlineData("i", "x")]
    [InlineData("i", " 5")]
    [InlineData("i", "2147483648")]
    [InlineData("i", "1.5")]
    [InlineData("l", "9223372036854775808")]
    [InlineData("d", "NaN")]
    [InlineData("d", "Infinity")]
    [InlineData("f", "1,5")]
    [InlineData("f", "1e39")]
    [InlineData("m", "1,000")]
    [InlineData("m", "x")]
    public async Task A_number_REST_refuses(string name, string value)
    {
        await Refused(ArgumentCases.Of("RoutesController_Numbers").Set(name, value));
        await Refused(ArgumentCases.Of("QueriesController_Numbers").Set(name, value));
    }

    [Theory(DisplayName = "[APIL-240 AC1] a flag, id or date REST's parser refuses is refused with the same text")]
    [InlineData("g", "abc")]
    [InlineData("g", " 22222222-2222-2222-2222-222222222222")]
    [InlineData("b", "yes")]
    [InlineData("b", "true ")]
    [InlineData("when", "12:00")]
    [InlineData("when", "never")]
    [InlineData("day", "2026-13-01")]
    [InlineData("day", "January")]
    public async Task A_text_REST_refuses(string name, string value)
    {
        await Refused(ArgumentCases.Of("RoutesController_Others").Set(name, value));
        await Refused(ArgumentCases.Of("QueriesController_Others").Set(name, value));
    }

    [Theory(DisplayName = "[APIL-240 AC1] a value sent twice is refused with REST's text")]
    [InlineData("QueriesController_Numbers", "i")]
    [InlineData("QueriesController_Numbers", "d")]
    [InlineData("QueriesController_Numbers", "m")]
    [InlineData("QueriesController_Others", "s")]
    [InlineData("QueriesController_Others", "when")]
    [InlineData("QueriesController_Optional", "i")]
    [InlineData("LimitsController_Texts", "tags")]
    public async Task A_repeated_value_is_refused(string action, string name) =>
        await Refused(ArgumentCases.Of(action).Set(name, "1", "1"));

    [Theory(DisplayName = "[APIL-240 AC1] an [ApiParam] rule refuses on the call what it refuses on REST")]
    [InlineData("LimitsController_Numbers", "i", "0")]
    [InlineData("LimitsController_Numbers", "i", "11")]
    [InlineData("LimitsController_Numbers", "d", "0.4")]
    [InlineData("LimitsController_Numbers", "d", "2.6")]
    [InlineData("LimitsController_Numbers", "l", "0")]
    [InlineData("LimitsController_Numbers", "m", "9.51")]
    [InlineData("LimitsController_Numbers", "f", "0.2")]
    [InlineData("LimitsController_Numbers", "f", "0.6")]
    [InlineData("LimitsController_Texts", "kind", "c")]
    [InlineData("LimitsController_Texts", "code", "a")]
    [InlineData("LimitsController_Texts", "code", "abcde")]
    [InlineData("LimitsController_Texts", "reference", "abc")]
    [InlineData("LimitsController_Texts", "day", "2026-02-30")]
    [InlineData("LimitsController_Texts", "tags", "abcd")]
    [InlineData("LimitsController_Many", "many", "y")]
    public async Task A_broken_rule_is_refused(string action, string name, string value) =>
        await Refused(ArgumentCases.Of(action).Set(name, value));

    [Theory(DisplayName = "[APIL-240 AC1] a value on the declared bound is taken as on REST")]
    [InlineData("i", "1")]
    [InlineData("i", "10")]
    [InlineData("d", "0.5")]
    [InlineData("m", "9.5")]
    [InlineData("f", "0.25")]
    [InlineData("f", "0.5")]
    public async Task A_bound_is_inside(string name, string value)
    {
        var request = ArgumentCases.Of("LimitsController_Numbers").Set(name, value);

        var rest = await Rest(request);
        var call = await Call(request);

        Assert.Equal(CallStatus.Ok, call.Status);
        Assert.Equal(rest.Arguments, call.Arguments);
    }

    [Fact(DisplayName = "[APIL-240 AC1] query names are matched without case and two spellings count as one, as on "
        + "REST")]
    public async Task Query_names_ignore_case()
    {
        var numbers = ArgumentCases.Of("QueriesController_Numbers");
        var upper = numbers.Without("i").Set("I", "5");

        var call = await Call(upper);

        Assert.Equal((await Rest(upper)).Arguments, call.Arguments);
        await Refused(numbers.Set("I", "6"));
    }

    [Theory(DisplayName = "[APIL-240 AC1] a number a decimal route constraint refuses is refused by the call")]
    [InlineData("RoutesController_Numbers", "m", "1e2")]
    [InlineData("RoutesController_Priced", "price", "1e2")]
    [InlineData("RoutesController_Priced", "price", "1,000")]
    public async Task A_number_the_router_refuses(string action, string name, string value)
    {
        var call = await Call(ArgumentCases.Of(action).Set(name, value));

        Assert.Equal(CallStatus.BadRequest, call.Status);
        Assert.Equal("route parameter '" + name + "' must be a valid decimal", call.Text);
        Assert.Null(call.Arguments);
    }

    private static async Task Refused(ArgumentRequest request)
    {
        var rest = await Rest(request);
        var call = await Call(request);

        Assert.Equal(CallStatus.BadRequest, rest.Status);
        Assert.Equal(CallStatus.BadRequest, call.Status);
        Assert.Equal(rest.Text, call.Text);
        Assert.Null(rest.Arguments);
        Assert.Null(call.Arguments);
        Assert.Empty(call.Log);
    }
}
