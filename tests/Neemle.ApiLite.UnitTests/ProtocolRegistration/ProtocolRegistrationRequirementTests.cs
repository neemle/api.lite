using Xunit;
using static Neemle.ApiLite.Tests.ProtocolRegistrationRun;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class ProtocolRegistrationRequirementTests
{
    [Fact(DisplayName = "[SEC][APIL-275 AC1] the module requires every service its marked actions need, and none "
        + "of an action the protocol does not mark")]
    public void The_marked_actions_state_their_services()
    {
        var stated = Stated(Module(Generate(Shop + Unmarked), AuthSurface.Grpc).Requires);

        Assert.Equal(
            [
                "IAdmissionStage | OrdersController.Open, OrdersController.Own, OrdersController.Add and 1 more",
                "IAuthenticator | OrdersController.Own, OrdersController.Add, OrdersController.Change",
                "IAuthorizer | OrdersController.Add",
                "Clock | OrdersController (constructor)",
            ],
            stated[..^1]);
        Assert.Matches(@"^IAuthenticator \| Shop\.OrdersController\.Change \(PUT \S*orders/one\) \| pat$", stated[^1]);
    }

    [Fact(DisplayName = "[SEC][APIL-275 AC1] an action of a declared model requires the model's service and its "
        + "denial audit, and no IAuthorizer where the model answers the permission")]
    public void A_model_action_states_the_model_services()
    {
        var run = Generate(Things, ModelRestHosts.LeaseVibe);

        Assert.Equal(
            [
                "LvAccess | ThingsController.Read, ThingsController.Change",
                "LvAudit | ThingsController.Change",
                "IAdmissionStage | ThingsController.Read, ThingsController.Change",
                "IAuthenticator | ThingsController.Read, ThingsController.Change",
            ],
            Stated(Module(run, AuthSurface.Grpc).Requires));
    }

    [Theory(DisplayName = "[SEC][APIL-275 AC1] with every action marked the module requires what the REST "
        + "registration of the same actions requires")]
    [InlineData(Shop, "")]
    [InlineData(Things, ModelRestHosts.LeaseVibe)]
    public void The_protocol_requires_what_rest_requires(string types, string declarations)
    {
        var (rest, protocols) = Registered(Generate(types, declarations, Rest()));

        Assert.Equal(Stated(Assert.Single(rest).Requires), Stated(Assert.Single(protocols).Requires));
    }

    [Fact(DisplayName = "[APIL-275 AC1] of two overloads only the marked one states its services")]
    public void An_unmarked_overload_states_nothing()
    {
        var run = Generate("""
            [ApiController("parts")]
            public sealed class PartsController
            {
                [Grpc] [Get("")] public Task<IResult> Read() => null!;
                [Authorize] [Get("{part}")] public Task<IResult> Read(Guid part) => null!;
            }
            """);

        Assert.Equal(["IAdmissionStage | PartsController.Read"], Stated(Module(run, AuthSurface.Grpc).Requires));
    }

    [Fact(DisplayName = "[APIL-275 AC1] a marker on the implementing part of a partial action is read with the "
        + "declaring part's security")]
    public void A_partial_action_is_one_action()
    {
        var run = Generate("""
            [ApiController("parts")]
            public sealed partial class PartsController
            {
                [Authorize] [Get("")] public partial Task<IResult> Read();

                [Grpc] public partial Task<IResult> Read() => null!;
            }
            """);

        Assert.Equal(
            ["IAdmissionStage | PartsController.Read", "IAuthenticator | PartsController.Read"],
            Stated(Module(run, AuthSurface.Grpc).Requires));
    }

    [Fact(DisplayName = "[APIL-275] the module carries the assembly, the surface and the options, paths and mapping "
        + "its protocol gave")]
    public void The_module_holds_what_the_protocol_gave()
    {
        var run = Generate(Shop);
        var module = Module(run, AuthSurface.Grpc);
        var off = new ApiLiteOptions();
        off.Grpc.Enabled = false;

        Assert.Equal(run.Output.AssemblyName, module.Assembly);
        Assert.True(module.Enabled(new ApiLiteOptions()));
        Assert.False(module.Enabled(off));
        Assert.Equal(["/Grpc"], module.Paths(off));
    }
}
