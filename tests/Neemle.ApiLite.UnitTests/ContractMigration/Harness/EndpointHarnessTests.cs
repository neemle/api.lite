using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-192: the stub authorizer of the endpoint harness implements the two-parameter member of IAuthorizer (the target
// contract, APIL-191) and is reached through the three-argument default of the interface; the recording authorizer stays
// three-argument because the rows that use it assert the tenant the generated code asked about (APIL-199 moves them).
[Trait("Layer", "Unit")]
public sealed class EndpointHarnessTests
{
    private static readonly Guid Tenant = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private static IEnumerable<System.Reflection.MethodInfo> Members(Type type) =>
        type.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance
            | System.Reflection.BindingFlags.DeclaredOnly)
            .Where(m => m.Name == nameof(IAuthorizer.HasPermissionAsync));

    [Theory(DisplayName = "the stub authorizer answers what it was built with, asked with a tenant, with none or by "
        + "the two-parameter member")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_stub_answers_what_it_was_built_with(bool granted)
    {
        IAuthorizer stub = new EndpointRuntimeHarness.StubAuthorizer(granted);

        Assert.Equal(granted, await stub.HasPermissionAsync("user", "items.write"));
        Assert.Equal(granted, await stub.HasPermissionAsync("user", "items.write", null));
        Assert.Equal(granted, await stub.HasPermissionAsync("user", "items.write", Tenant));
    }

    [Fact(DisplayName = "the stub authorizer declares the two-parameter member and no three-parameter one")]
    public void The_stub_is_two_parameter()
    {
        var parameters = Members(typeof(EndpointRuntimeHarness.StubAuthorizer))
            .Select(m => m.GetParameters().Select(p => p.ParameterType).ToArray()).ToArray();

        Assert.Equal([[typeof(string), typeof(string)]], parameters);
    }

    [Fact(DisplayName = "the recording authorizer stays three-argument and records the tenant it was asked about")]
    public async Task The_recorder_stays_three_argument()
    {
        var recorder = new EndpointRuntimeHarness.RecordingAuthorizer(true);

        var granted = await ((IAuthorizer)recorder).HasPermissionAsync("user", "items.write", Tenant);

        Assert.True(granted);
        Assert.Equal([("user", "items.write", (Guid?)Tenant)], recorder.Calls);
        Assert.Equal(
            [[typeof(string), typeof(string), typeof(Guid?)]],
            Members(typeof(EndpointRuntimeHarness.RecordingAuthorizer))
                .Select(m => m.GetParameters().Select(p => p.ParameterType).ToArray()).ToArray());
    }
}
