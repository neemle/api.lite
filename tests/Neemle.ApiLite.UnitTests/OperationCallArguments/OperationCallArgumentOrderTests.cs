using Xunit;
using static Neemle.ApiLite.Tests.ArgumentRun;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class OperationCallArgumentOrderTests
{
    [Theory(DisplayName = "[APIL-240 AC4] a refused permission answers before any value is judged, and an absent one "
        + "is not reported")]
    [InlineData("GuardedController_Free", "authorizer", "0")]
    [InlineData("GuardedController_Free", "authorizer", "x")]
    [InlineData("GuardedController_Free", "authorizer", null)]
    [InlineData("GuardedController_Noted", "permission", "0")]
    [InlineData("GuardedController_Noted", "permission", null)]
    [InlineData("GuardedController_Noted", "reach", "x")]
    [InlineData("GuardedController_Tenanted", "permission", "x")]
    public async Task Permission_answers_first(string action, string refused, string? size)
    {
        var request = ArgumentCases.Of(action) with { Refuse = refused };
        request = size is null ? request.Without("size") : request.Set("size", size);

        var rest = await Rest(request);
        var call = await Call(request);

        Assert.Equal(CallStatus.Forbidden, call.Status);
        Assert.Equal(ApiHelpers.ForbiddenText, call.Text);
        Assert.Equal(rest.Status, call.Status);
        Assert.Equal(rest.Checked, call.Checked);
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

    [Fact(DisplayName = "[APIL-240] a value is judged after permission and before the controller is constructed")]
    public async Task A_value_is_judged_before_the_controller()
    {
        var request = ArgumentCases.Of("GuardedController_Free").Set("size", "0");

        var rest = await Rest(request);
        var call = await Call(request);

        Assert.Equal(CallStatus.BadRequest, call.Status);
        Assert.Equal(rest.Text, call.Text);
        Assert.Equal(["authorizer args.read"], call.Log);
    }
}
