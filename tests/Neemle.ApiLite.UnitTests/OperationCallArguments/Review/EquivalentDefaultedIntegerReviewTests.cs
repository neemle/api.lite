using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Primitives;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
[Trait("Review", "APIL-240 FULL 4")]
public sealed class EquivalentDefaultedIntegerReviewTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Equivalent_defaulted_integer_routes_share_one_call(
        bool constrainedFirst)
    {
        const string legacy = "[Get(\"legacy/{page=7}\")]";
        const string current = "[Put(\"current/{page:int=7}\")]";

        var routes = constrainedFirst
            ? current + " " + legacy
            : legacy + " " + current;

        var source = ArgumentHost.Source
            .Replace(
                "[Get(\"pages/{page:int=7}/{lang=en}\")]",
                routes,
                StringComparison.Ordinal)
            .Replace(
                "Pages(int page, string lang) => Seen.Ran(page, lang)",
                "Pages(int page) => Seen.Ran(page)",
                StringComparison.Ordinal);

        var run = OperationCallFixture.Generate(
            source,
            BuildProperties.None,
            new ProtocolGenerator(),
            new JsonCodecGenerator(),
            new ApiGenerator());

        var controller = run.Output.GetTypeByMetadataName(
            "Shop.RoutesController");

        Assert.NotNull(controller);

        var actions = ApiGenerator.ReadController(controller).Actions
            .Where(a => a.Name == "Pages")
            .ToArray();

        Assert.Equal(2, actions.Length);

        Assert.All(actions, action =>
        {
            var parameter = Assert.Single(action.Params);
            Assert.Equal("route", parameter.Kind);
            Assert.Equal("int", parameter.QueryType);
            Assert.True(parameter.QueryRequired);
        });

        Assert.DoesNotContain(run.Diagnostics, d =>
            d.Id == "APILITE069"
            && d.GetMessage().Contains("Pages", StringComparison.Ordinal));

        EndpointRuntimeHarness.AssertNoErrors("generator", run.Diagnostics);

        Assert.Single(OperationCallFixture.Files(run).Where(name =>
            name.StartsWith("RoutesController_Pages_", StringComparison.Ordinal)));

        var assembly = GeneratedFixture.Load(run);
        var method = OperationCallFixture.Find(
            assembly, "RoutesController_Pages");

        Assert.NotNull(method);

        foreach (var value in new string?[]
        {
            null, "2", "", "abc", " 2", "2147483648"
        })
        {
            var script = new OperationScript();
            var context = OperationCallFixture.Context(
                script, ArgumentRun.User);

            var values = new Dictionary<string, StringValues>(
                StringComparer.Ordinal);

            if (value is not null)
                values.Add("page", new StringValues(value));

            var request = new OperationRequest(values, null);

            var result = await (Task<CallResult>)method.Invoke(
                null,
                [context, request, CancellationToken.None])!;

            if (value is null or "2")
            {
                Assert.Equal(CallStatus.Ok, result.Status);
                Assert.Contains(
                    value is null ? "args 7" : "args 2",
                    script.Log);
            }
            else
            {
                Assert.Equal(CallStatus.BadRequest, result.Status);
                Assert.Equal(
                    "route parameter 'page' must be a valid int",
                    result.Text);
                Assert.DoesNotContain("controller", script.Log);
                Assert.DoesNotContain("action", script.Log);
            }
        }
    }
}
