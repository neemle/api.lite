using Xunit;
using static Neemle.ApiLite.Tests.OperationCallGateRun;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class OperationCallGateOrderTests
{
    private static readonly string Tenant = GateVerdicts.Tenant.ToString();

    [Fact(DisplayName = "[APIL-238 AC1] the call runs the actor scope, the model gates, the admission stage, the "
        + "permission, the controller and the action, each once and in that order")]
    public async Task The_steps_run_in_RESTs_order()
    {
        var seen = await Call(Of("Written"));

        Assert.Equal(CallStatus.Ok, seen.Status);
        Assert.Equal(
            [
                "enter " + User, "reach note " + Note, "parent " + Note, "stage " + Tenant + " " + Note + "   ",
                "permission notes.write " + User + " " + Tenant, "controller", "action", "exit",
            ],
            seen.Log);
    }

    [Theory(DisplayName = "[APIL-238 AC1, AC3, AC4] a call asks what the endpoint asks, in its order, and refuses "
        + "where it refuses with its text")]
    [InlineData("Reached", "", CallStatus.Ok)]
    [InlineData("Reached", "reach", CallStatus.Forbidden)]
    [InlineData("Owned", "", CallStatus.Ok)]
    [InlineData("Owned", "owner", CallStatus.Forbidden)]
    [InlineData("Written", "", CallStatus.Ok)]
    [InlineData("Written", "reach", CallStatus.Forbidden)]
    [InlineData("Written", "parent", CallStatus.Forbidden)]
    [InlineData("Written", "stage", CallStatus.Forbidden)]
    [InlineData("Written", "permission", CallStatus.Forbidden)]
    [InlineData("Written", "stage,permission", CallStatus.Forbidden)]
    [InlineData("Written", "reach,stage", CallStatus.Forbidden)]
    [InlineData("Read", "", CallStatus.Ok)]
    [InlineData("Read", "permission", CallStatus.Forbidden)]
    [InlineData("Org", "", CallStatus.Ok)]
    [InlineData("Org", "reach", CallStatus.Forbidden)]
    [InlineData("Job", "", CallStatus.Ok)]
    [InlineData("Job", "reach", CallStatus.Forbidden)]
    [InlineData("Run", "", CallStatus.Ok)]
    [InlineData("Run", "reach", CallStatus.Forbidden)]
    [InlineData("Free", "", CallStatus.Ok)]
    [InlineData("Free", "authorizer", CallStatus.Forbidden)]
    [InlineData("Plain", "", CallStatus.Ok)]
    [InlineData("Plain", "stage", CallStatus.Forbidden)]
    [InlineData("Skipped", "", CallStatus.Ok)]
    [InlineData("Skipped", "authorizer", CallStatus.Forbidden)]
    [InlineData("Any", "", CallStatus.Ok)]
    [InlineData("Any", "stage", CallStatus.Forbidden)]
    public async Task A_call_checks_as_the_endpoint(string action, string refuse, CallStatus status)
    {
        var request = Of(action) with { Refuse = refuse };

        var rest = await Rest(request);
        var call = await Call(request);

        Assert.Equal(status, call.Status);
        Assert.Equal(rest.Status, call.Status);
        Assert.Equal(rest.Text, call.Text);
        Assert.Equal(rest.Log, call.Log);
        Assert.Equal(status == CallStatus.Ok, call.Log.Contains("action"));
    }

    [Theory(DisplayName = "[APIL-238 AC3] an admission stage that answered gives StageAnswered, with no text, and "
        + "nothing runs after it")]
    [InlineData("Written")]
    [InlineData("Plain")]
    [InlineData("Any")]
    public async Task An_answered_stage_stands(string action)
    {
        var request = Of(action) with { Refuse = "stage", StageStatus = 429 };

        var rest = await Rest(request);
        var call = await Call(request);

        Assert.Equal(CallStatus.StageAnswered, call.Status);
        Assert.Null(call.Text);
        Assert.Equal(rest.Status, call.Status);
        Assert.Equal(rest.Log, call.Log);
        Assert.DoesNotContain("controller", call.Log);
    }

    [Theory(DisplayName = "[APIL-238 AC4] a refused permission is filed once as the declared denial audit, with the "
        + "endpoint's actor, type, id, attempted operation and model ids")]
    [InlineData("Written", "00000000-0000-0000-0000-000000000000")]
    [InlineData("Note", OperationCallGateRun.Note)]
    public async Task A_refused_permission_is_filed(string action, string entity)
    {
        var request = Of(action) with { Refuse = "permission" };

        var rest = await Rest(request);
        var call = await Call(request);

        var row = "audit " + User + " note " + entity + " write " + Tenant + " " + Note;
        Assert.Equal([row], call.Log.Where(x => x.StartsWith("audit ", StringComparison.Ordinal)));
        Assert.Equal([row], rest.Log.Where(x => x.StartsWith("audit ", StringComparison.Ordinal)));
    }

    [Theory(DisplayName = "[APIL-238 AC4] no other refusal files a row")]
    [InlineData("reach")]
    [InlineData("parent")]
    [InlineData("stage")]
    public async Task Another_refusal_files_nothing(string refuse)
    {
        var call = await Call(Of("Written") with { Refuse = refuse });

        Assert.DoesNotContain(call.Log, x => x.StartsWith("audit ", StringComparison.Ordinal));
    }
}
