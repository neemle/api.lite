using Xunit;
using static Neemle.ApiLite.Tests.ArgumentRun;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class OperationCallArgumentCallerTests
{
    [Fact(DisplayName = "[APIL-240 AC3] [CurrentPat] is null and [CurrentUser] is the authenticated id, as on REST")]
    public async Task Current_user_and_token()
    {
        var request = ArgumentCases.Of("CallersController_Who");

        var rest = await Rest(request);
        var call = await Call(request);

        Assert.Equal("args " + User + "|null", call.Arguments);
        Assert.Equal(rest.Arguments, call.Arguments);
    }

    [Theory(DisplayName = "[APIL-240 AC3] a value sent under the name of a supplied parameter is not read")]
    [InlineData("user", "99999999-9999-9999-9999-999999999999")]
    [InlineData("pat", "secret")]
    public async Task A_supplied_parameter_is_never_sent(string name, string value)
    {
        var request = ArgumentCases.Of("CallersController_Who").Set(name, value);

        var call = await Call(request);

        Assert.Equal("args " + User + "|null", call.Arguments);
    }

    [Fact(DisplayName = "[APIL-240] a subject that is no GUID where the action takes a Guid is REST's request error")]
    public async Task A_subject_that_is_no_guid()
    {
        var request = ArgumentCases.Of("CallersController_Who") with { User = "alice" };

        var rest = await Rest(request);
        var call = await Call(request);

        Assert.Equal(CallStatus.BadRequest, call.Status);
        Assert.Equal(rest.Text, call.Text);
        Assert.Null(call.Arguments);
    }

    [Fact(DisplayName = "[APIL-240] a string [CurrentUser] takes the subject as it is, and the action's token is the "
        + "call's")]
    public async Task A_text_subject()
    {
        using var token = new CancellationTokenSource();
        var request = ArgumentCases.Of("CallersController_Subject") with { User = "alice" };

        var rest = await Rest(request);
        var call = await Call(request, token.Token);

        Assert.Equal("args null|" + ArgumentCases.Guid + "|'alice'|1", call.Arguments);
        Assert.Equal(rest.Arguments, call.Arguments);
    }
}
