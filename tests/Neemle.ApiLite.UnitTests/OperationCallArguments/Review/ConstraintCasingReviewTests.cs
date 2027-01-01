using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Constraints;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
[Trait("Review", "APIL-240 FULL 7")]
public sealed class ConstraintCasingReviewTests
{
    [Theory]
    [InlineData("Guid", "guid", "g", "RoutesController_Others")]
    [InlineData("Int", "int", "i", "RoutesController_Numbers")]
    [InlineData("Decimal", "decimal", "m", "RoutesController_Numbers")]
    [InlineData("Required", "required", "name", "RoutesController_Named")]
    public void Built_in_constraint_names_follow_the_router_comparer(
        string spelling,
        string canonical,
        string parameter,
        string action)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddRouting();

        using var provider = services.BuildServiceProvider();

        var resolver = provider.GetRequiredService<IInlineConstraintResolver>();

        var expected = resolver.ResolveConstraint(canonical);
        var actual = resolver.ResolveConstraint(spelling);

        Assert.NotNull(expected);
        Assert.NotNull(actual);
        Assert.Equal(expected.GetType(), actual.GetType());

        var original = "{" + parameter + ":" + canonical + "}";
        var replacement = "{" + parameter + ":" + spelling + "}";

        var source = ArgumentHost.Source.Replace(
            original,
            replacement,
            StringComparison.Ordinal);

        Assert.NotEqual(ArgumentHost.Source, source);

        var run = OperationCallFixture.Generate(
            source,
            BuildProperties.None,
            new ProtocolGenerator(),
            new JsonCodecGenerator(),
            new ApiGenerator());

        Assert.DoesNotContain(run.Diagnostics, diagnostic =>
            diagnostic.Id == "APILITE069"
            && diagnostic.GetMessage().Contains(
                spelling, StringComparison.Ordinal));

        EndpointRuntimeHarness.AssertNoErrors("generator", run.Diagnostics);

        Assert.Single(OperationCallFixture.Files(run), name =>
            name.StartsWith(action + "_", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Mixed_case_decimal_still_enforces_the_router_grammar()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddRouting();

        using var provider = services.BuildServiceProvider();

        var resolver = provider.GetRequiredService<IInlineConstraintResolver>();

        Assert.IsType<DecimalRouteConstraint>(
            resolver.ResolveConstraint("Decimal"));

        var source = ArgumentHost.Source.Replace(
            "{m:decimal}",
            "{m:Decimal}",
            StringComparison.Ordinal);

        var run = OperationCallFixture.Generate(
            source,
            BuildProperties.None,
            new ProtocolGenerator(),
            new JsonCodecGenerator(),
            new ApiGenerator());

        EndpointRuntimeHarness.AssertNoErrors("generator", run.Diagnostics);

        var assembly = GeneratedFixture.Load(run);
        var method = OperationCallFixture.Find(
            assembly,
            "RoutesController_Numbers");

        Assert.NotNull(method);

        var script = new OperationScript();
        var context = OperationCallFixture.Context(script, ArgumentRun.User);

        var values = ArgumentCases.Of("RoutesController_Numbers")
            .Set("m", "1e2")
            .Grouped(StringComparer.Ordinal);

        var request = new OperationRequest(values, null);

        var result = await (Task<CallResult>)method.Invoke(
            null,
            [context, request, CancellationToken.None])!;

        Assert.Equal(CallStatus.BadRequest, result.Status);
        Assert.Equal("route parameter 'm' must be a valid decimal", result.Text);
        Assert.DoesNotContain("action", script.Log);
    }
}
