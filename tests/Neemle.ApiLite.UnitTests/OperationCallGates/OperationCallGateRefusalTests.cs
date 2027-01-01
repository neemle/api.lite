using Xunit;
using static Neemle.ApiLite.Tests.OperationCallGateRun;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class OperationCallGateRefusalTests
{
    private const string NotGuid = "the current user's identifier is not a GUID";

    [Theory(DisplayName = "[APIL-238 AC2] a protected action with no caller is Unauthenticated and asks nothing")]
    [InlineData("Reached")]
    [InlineData("Written")]
    [InlineData("Org")]
    [InlineData("Free")]
    [InlineData("Plain")]
    [InlineData("Note")]
    public async Task No_caller_asks_nothing(string action)
    {
        var request = Of(action) with { User = null };

        var rest = await Rest(request);
        var call = await Call(request);

        Assert.Equal(CallStatus.Unauthenticated, call.Status);
        Assert.Equal(ApiHelpers.UnauthorizedText, call.Text);
        Assert.Equal(rest.Status, call.Status);
        Assert.Empty(call.Log);
        Assert.Empty(rest.Log);
    }

    [Theory(DisplayName = "[APIL-238 AC2] a subject that is no GUID where a question takes the caller answers as "
        + "the endpoint does, and asks nothing")]
    [InlineData("Reached", true)]
    [InlineData("Written", true)]
    [InlineData("Org", true)]
    [InlineData("Plain", true)]
    [InlineData("Reached", false)]
    [InlineData("Written", false)]
    public async Task A_subject_that_is_no_GUID_asks_nothing(string action, bool actor)
    {
        var request = Of(action) with { User = "alice", Actor = actor };

        var rest = await Rest(request);
        var call = await Call(request);

        Assert.Equal(CallStatus.BadRequest, call.Status);
        Assert.Equal(NotGuid, call.Text);
        Assert.Equal(rest.Text, call.Text);
        Assert.Empty(call.Log);
        Assert.Empty(rest.Log);
    }

    [Theory(DisplayName = "[APIL-238 AC2] a subject that is no GUID where none is needed is served as on REST")]
    [InlineData("Free")]
    [InlineData("Plain")]
    public async Task A_subject_no_question_takes_is_served(string action)
    {
        var request = Of(action) with { User = "alice", Actor = false };

        var rest = await Rest(request);
        var call = await Call(request);

        Assert.Equal(CallStatus.Ok, call.Status);
        Assert.Equal(rest.Log, call.Log);
    }

    [Theory(DisplayName = "[APIL-238 AC2] a model id that was not sent, or sent empty, is refused before the gate "
        + "is asked")]
    [InlineData("Reached", "tenantId", "route parameter 'tenantId' must be a valid guid")]
    [InlineData("Owned", "tenantId", "route parameter 'tenantId' must be a valid guid")]
    [InlineData("Written", "noteId", "route parameter 'noteId' must be a valid guid")]
    [InlineData("Org", "orgId", "route parameter 'orgId' is required")]
    [InlineData("Job", "jobId", "route parameter 'jobId' must be a valid int")]
    [InlineData("Run", "runId", "route parameter 'runId' must be a valid long")]
    [InlineData("Note", "noteId", "route parameter 'noteId' must be a valid guid")]
    public async Task A_missing_model_id_asks_no_gate(string action, string name, string text)
    {
        var absent = Of(action) with { Values = new() };
        var empty = Of(action) with { Values = new() { [name] = "" } };

        foreach (var request in new[] { absent, empty })
        {
            var call = await Call(request);

            Assert.Equal(CallStatus.BadRequest, call.Status);
            Assert.Equal(text, call.Text);
            Assert.Equal(["enter " + User, "exit"], call.Log);
        }
    }

    [Theory(DisplayName = "[APIL-238 AC2] a model id the endpoint's parser refuses is refused with its text")]
    [InlineData("Reached", "tenantId", "x")]
    [InlineData("Written", "noteId", " 33333333-3333-3333-3333-333333333333")]
    [InlineData("Job", "jobId", "7.5")]
    [InlineData("Run", "runId", "9 ")]
    public async Task A_malformed_model_id_is_refused_as_on_REST(string action, string name, string sent)
    {
        var request = Of(action) with { Values = new() { [name] = sent } };

        var rest = await Rest(request);
        var call = await Call(request);

        Assert.Equal(CallStatus.BadRequest, call.Status);
        Assert.Equal(rest.Status, call.Status);
        Assert.Equal(rest.Text, call.Text);
        Assert.Equal(rest.Log, call.Log);
    }

    [Theory(DisplayName = "[APIL-238 AC6] a masked action answers a refusal by gate, admission or permission as "
        + "NotFound with its mask, where REST answers 403")]
    [InlineData("reach")]
    [InlineData("parent")]
    [InlineData("stage")]
    [InlineData("permission")]
    public async Task A_masked_gate_refusal_is_not_found(string refuse)
    {
        var request = Of("Note") with { Refuse = refuse };

        var rest = await Rest(request);
        var call = await Call(request);

        Assert.Equal(CallStatus.Forbidden, rest.Status);
        Assert.Equal(CallStatus.NotFound, call.Status);
        Assert.Equal("No such note", call.Text);
        Assert.Equal(rest.Log, call.Log);
        Assert.DoesNotContain("action", call.Log);
    }

    [Fact(DisplayName = "[APIL-238 AC3, AC6] a stage that answered a masked action stands as it is")]
    public async Task A_masked_answered_stage_stands()
    {
        var call = await Call(Of("Note") with { Refuse = "stage", StageStatus = 429 });

        Assert.Equal(CallStatus.StageAnswered, call.Status);
        Assert.Null(call.Text);
    }
}
