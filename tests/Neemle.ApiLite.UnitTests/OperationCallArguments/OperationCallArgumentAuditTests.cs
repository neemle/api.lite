using Xunit;
using static Neemle.ApiLite.Tests.ArgumentRun;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class OperationCallArgumentAuditTests
{
    private const string Entity = "33333333-3333-3333-3333-333333333333";

    [Fact(DisplayName = "[APIL-240] a refused permission files the denial with the entity id its declaration names, "
        + "as on REST")]
    public async Task A_named_entity_id_is_filed()
    {
        var request = ArgumentCases.Of("GuardedController_Noted").Set("id", Entity) with { Refuse = "permission" };

        var rest = await Rest(request);
        var call = await Call(request);

        Assert.Equal(CallStatus.Forbidden, call.Status);
        Assert.Contains(
            "audit " + User + " note " + Entity + " read " + ArgumentCases.Guid, call.Log);
        Assert.Equal(rest.Checked, call.Checked);
    }

    [Fact(DisplayName = "[APIL-240] an entity id that is the model's own token is filed, as on REST")]
    public async Task A_model_entity_id_is_filed()
    {
        var request = ArgumentCases.Of("GuardedController_Tenanted") with { Refuse = "permission" };

        var rest = await Rest(request);
        var call = await Call(request);

        Assert.Contains(
            "audit " + User + " tenant " + ArgumentCases.Guid + " read " + ArgumentCases.Guid, call.Log);
        Assert.Equal(rest.Checked, call.Checked);
    }

    [Theory(DisplayName = "[APIL-240] a named entity id that cannot be read is refused before permission is asked")]
    [InlineData("abc")]
    [InlineData("")]
    public async Task An_unreadable_entity_id_asks_nothing(string id)
    {
        var request = ArgumentCases.Of("GuardedController_Noted").Set("id", id) with { Refuse = "permission" };

        var rest = await Rest(request);
        var call = await Call(request);

        Assert.Equal(CallStatus.BadRequest, call.Status);
        Assert.Equal("route parameter 'id' must be a valid guid", call.Text);
        Assert.Equal(rest.Text, call.Text);
        Assert.Empty(call.Log);
    }

    [Fact(DisplayName = "[APIL-240] the action gets the entity id the audit names")]
    public async Task The_action_gets_the_audited_id()
    {
        var request = ArgumentCases.Of("GuardedController_Noted").Set("id", Entity);

        var call = await Call(request);

        Assert.Equal("args " + Entity + "|3", call.Arguments);
    }
}
