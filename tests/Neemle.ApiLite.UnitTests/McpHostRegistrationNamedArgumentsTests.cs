// APIL-27 FULL round 2 N2-3 (DEV rows around the reviewer artifact A13)
using System.Reflection;
using Xunit;

namespace Neemle.ApiLite.Tests;

// What a caller of the previous release can still write: the three-argument constructor by position (binary
// compatibility, pinned by McpHostRegistrationShapeTests) and the three arguments by NAME (source compatibility): the
// fourth parameter of the record's own constructor is optional, as it was.
[Trait("Layer", "Unit")]
public sealed class McpHostRegistrationNamedArgumentsTests
{
    private static readonly string[] Named = ["Assembly", "Host", "Create", "Requires"];

    private static ConstructorInfo Primary() =>
        typeof(ApiLiteMcpHostRegistration).GetConstructors()
            .Single(c => c.GetParameters().Length == 4);

    [Fact(DisplayName = "[APIL-27][N2-3] the record's constructor names its parameters Assembly, Host, Create and "
        + "Requires, and Requires is optional with the default null")]
    public void The_fourth_parameter_is_optional_and_null()
    {
        var parameters = Primary().GetParameters();

        Assert.Equal(Named, parameters.Select(p => p.Name));
        Assert.All(parameters.Take(3), p => Assert.False(p.IsOptional));
        Assert.True(parameters[3].IsOptional);
        Assert.True(parameters[3].HasDefaultValue);
        Assert.Null(parameters[3].DefaultValue);
    }

    [Fact(DisplayName = "[APIL-27][N2-3] both constructors are public: the four-parameter one the record declares "
        + "and the three-parameter one of the previous release")]
    public void Both_constructors_are_public()
    {
        var shapes = typeof(ApiLiteMcpHostRegistration).GetConstructors()
            .Select(c => c.GetParameters().Length).Order().ToArray();

        Assert.Equal([3, 4], shapes);
    }

    [Fact(DisplayName = "[APIL-27][N2-3] a three-argument call (by position) and a call that leaves Requires out "
        + "both declare no requirement")]
    public void Leaving_requires_out_declares_none()
    {
        Func<IServiceProvider, McpHost> create = _ => null!;
        var requirement = new ApiLiteRequirement(typeof(IAuthorizer), "site");

        var positional = new ApiLiteMcpHostRegistration("a", "h", create);
        var withRequirement = new ApiLiteMcpHostRegistration("a", "h", create, [requirement]);

        Assert.Null(positional.Requires);
        Assert.Equal("a", positional.Assembly);
        Assert.Equal("h", positional.Host);
        Assert.Same(create, positional.Create);
        Assert.Equal([requirement], withRequirement.Requires);
    }
}
