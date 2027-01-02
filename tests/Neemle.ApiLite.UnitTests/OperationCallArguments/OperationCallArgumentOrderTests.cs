using Xunit;
using static Neemle.ApiLite.Tests.ArgumentRun;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class OperationCallArgumentOrderTests
{
    [Theory(DisplayName = "[APIL-240 AC4] a query value that fails, or is required and absent, answers 400 before "
        + "any permission is asked")]
    [InlineData("GuardedController_Free", "authorizer", "0")]
    [InlineData("GuardedController_Free", "authorizer", "x")]
    [InlineData("GuardedController_Free", "authorizer", null)]
    [InlineData("GuardedController_Noted", "permission", "0")]
    [InlineData("GuardedController_Noted", "permission", null)]
    [InlineData("GuardedController_Noted", "reach", "x")]
    [InlineData("GuardedController_Tenanted", "permission", "x")]
    public async Task The_value_answers_first(string action, string refused, string? size)
    {
        var request = ArgumentCases.Of(action) with { Refuse = refused };
        request = size is null ? request.Without("size") : request.Set("size", size);

        var rest = await Rest(request);
        var call = await Call(request);

        Assert.Equal(CallStatus.BadRequest, call.Status);
        Assert.Equal(rest.Status, call.Status);
        Assert.Equal(rest.Text, call.Text);
        Assert.Empty(call.Checked);
        Assert.Empty(rest.Checked);
        Assert.Null(call.Arguments);
        Assert.DoesNotContain("controller", call.Log);
    }

    [Theory(DisplayName = "[APIL-240 AC4] a caller that is not authenticated learns nothing about its values")]
    [InlineData("GuardedController_Free")]
    [InlineData("CallersController_Subject")]
    public async Task Authentication_answers_first(string action)
    {
        var request = ArgumentCases.Of(action).Set("size", "x").Set("page", "x") with { User = null };

        var call = await Call(request);

        Assert.Equal(CallStatus.Unauthenticated, call.Status);
        Assert.Empty(call.Log);
    }

    [Fact(DisplayName = "[APIL-240] a value is judged before the permission and the controller")]
    public async Task A_value_is_judged_before_the_controller()
    {
        var request = ArgumentCases.Of("GuardedController_Free").Set("size", "0");

        var rest = await Rest(request);
        var call = await Call(request);

        Assert.Equal(CallStatus.BadRequest, call.Status);
        Assert.Equal(rest.Text, call.Text);
        Assert.Empty(call.Log);
    }
}
