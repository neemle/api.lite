using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class EndpointHarnessTests
{
    private static IEnumerable<System.Reflection.MethodInfo> Members(Type type) =>
        type.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance
            | System.Reflection.BindingFlags.DeclaredOnly)
            .Where(m => m.Name == nameof(IAuthorizer.HasPermissionAsync));

    [Theory(DisplayName = "the stub authorizer answers what it was built with, asked by the two-parameter member")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_stub_answers_what_it_was_built_with(bool granted)
    {
        IAuthorizer stub = new EndpointRuntimeHarness.StubAuthorizer(granted);

        Assert.Equal(granted, await stub.HasPermissionAsync("user", "items.write"));
    }

    [Fact(DisplayName = "the stub authorizer declares the two-parameter member and no three-parameter one")]
    public void The_stub_is_two_parameter()
    {
        var parameters = Members(typeof(EndpointRuntimeHarness.StubAuthorizer))
            .Select(m => m.GetParameters().Select(p => p.ParameterType).ToArray()).ToArray();

        Assert.Equal([[typeof(string), typeof(string)]], parameters);
    }

    [Fact(DisplayName = "[APIL-199] the recording authorizer declares the two-parameter member and records what it was "
        + "asked")]
    public async Task The_recorder_is_two_parameter()
    {
        var recorder = new EndpointRuntimeHarness.RecordingAuthorizer(true);

        var granted = await ((IAuthorizer)recorder).HasPermissionAsync("user", "items.write");

        Assert.True(granted);
        Assert.Equal([("user", "items.write")], recorder.Calls);
        Assert.Equal(
            [[typeof(string), typeof(string)]],
            Members(typeof(EndpointRuntimeHarness.RecordingAuthorizer))
                .Select(m => m.GetParameters().Select(p => p.ParameterType).ToArray()).ToArray());
    }
}
