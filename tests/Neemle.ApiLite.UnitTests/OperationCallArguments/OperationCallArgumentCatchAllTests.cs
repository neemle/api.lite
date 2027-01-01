using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Constraints;
using Microsoft.Extensions.Primitives;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class OperationCallArgumentCatchAllTests
{
    private static readonly Lazy<System.Reflection.Assembly> Constrained = new(() => Load(ArgumentHost.Source
        .Replace("maybe/{number:int?}", "maybe/{**number:int}", StringComparison.Ordinal)
        .Replace("priced/{price:decimal?}", "priced/{**price:decimal}", StringComparison.Ordinal)));

    [Theory(DisplayName = "[APIL-240 AC1] an omitted constrained catch-all is refused, as REST's router refuses it")]
    [InlineData("RoutesController_Maybe", "number", "int", "3", "args 3")]
    [InlineData("RoutesController_Priced", "price", "decimal", "2.5", "args 2.5")]
    public async Task An_omitted_constrained_catch_all(
        string action, string name, string kind, string sent, string ran)
    {
        IRouteConstraint router = kind == "int" ? new IntRouteConstraint() : new DecimalRouteConstraint();
        Assert.False(router.Match(
            new DefaultHttpContext(), null, name, new RouteValueDictionary(), RouteDirection.IncomingRequest));

        var omitted = await Call(action, new());
        var empty = await Call(action, new() { [name] = "" });
        var taken = await Call(action, new() { [name] = sent });

        foreach (var (result, script) in new[] { omitted, empty })
        {
            Assert.Equal(CallStatus.BadRequest, result.Status);
            Assert.Equal("route parameter '" + name + "' is required", result.Text);
            Assert.DoesNotContain("controller", script.Log);
        }

        Assert.Equal(CallStatus.Ok, taken.Result.Status);
        Assert.Contains(ran, taken.Script.Log);
    }

    [Fact(DisplayName = "[APIL-240 AC2] an omitted constrained catch-all with a default takes the default")]
    public async Task A_defaulted_constrained_catch_all()
    {
        var source = ArgumentHost.Source
            .Replace("pages/{page:int=7}/{lang=en}", "pages/{**page:int=7}", StringComparison.Ordinal)
            .Replace("Pages(int page, string lang) => Seen.Ran(page, lang)", "Pages(int page) => Seen.Ran(page)",
                StringComparison.Ordinal);

        var (result, script) = await Call(Load(source), "RoutesController_Pages", new());

        Assert.Equal(CallStatus.Ok, result.Status);
        Assert.Contains("args 7", script.Log);
    }

    private static System.Reflection.Assembly Load(string source)
    {
        var run = OperationCallFixture.Generate(
            source, BuildProperties.None, new ProtocolGenerator(), new JsonCodecGenerator(), new ApiGenerator());
        EndpointRuntimeHarness.AssertNoErrors("generator", run.Diagnostics);
        return GeneratedFixture.Load(run);
    }

    private static Task<(CallResult Result, OperationScript Script)> Call(
        string action, Dictionary<string, StringValues> values) => Call(Constrained.Value, action, values);

    private static async Task<(CallResult Result, OperationScript Script)> Call(
        System.Reflection.Assembly assembly, string action, Dictionary<string, StringValues> values)
    {
        var script = new OperationScript();
        var context = OperationCallFixture.Context(script, ArgumentRun.User);
        var method = OperationCallFixture.Find(assembly, action);
        Assert.NotNull(method);

        var result = await (Task<CallResult>)method.Invoke(
            null, [context, new OperationRequest(values, null), CancellationToken.None])!;

        return (result, script);
    }
}
