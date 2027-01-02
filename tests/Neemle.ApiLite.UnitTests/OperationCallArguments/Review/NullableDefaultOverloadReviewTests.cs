using System.Reflection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
[Trait("Review", "APIL-240 FULL 12")]
public sealed class NullableDefaultOverloadReviewTests
{
    private const string Source = """
        #nullable enable
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Tests;

        namespace Shop
        {
            [ApiController("reports")]
            public sealed class Reports
            {
                [Grpc]
                [Get("annual")]
                public Task<Outcome<int>> Get(int? year = 2025)
                {
                    OperationScript.Current.Log.Add("annual " + year);
                    return OperationScript.Current.Answer(1);
                }

                [Get("item/{id}")]
                public Task<Outcome<int>> Get(int id)
                {
                    OperationScript.Current.Log.Add("item " + id);
                    return OperationScript.Current.Answer(2);
                }
            }
        }
        """;

    private static readonly Lazy<Assembly> Built = new(() =>
    {
        var run = OperationCallFixture.Generate(
            Source, BuildProperties.None,
            new ProtocolGenerator(), new JsonCodecGenerator(), new ApiGenerator());
        EndpointRuntimeHarness.AssertNoErrors("generator", run.Diagnostics);
        return GeneratedFixture.Load(run);
    });

    [Theory]
    [InlineData(null, "2025")]
    [InlineData("2024", "2024")]
    public async Task Rest_invokes_the_declared_nullable_overload(string? sent, string expected)
    {
        var script = new OperationScript();
        var context = OperationCallFixture.Context(script, ArgumentRun.User);
        context.Request.Query = new QueryCollection(Values(sent));

        var response = await OperationCallFixture.Rest(
            Built.Value, "/api/v1/reports/annual", context);

        Assert.Equal(200, response.StatusCode);
        Assert.Equal(["annual " + expected, "action"], script.Log);
    }

    [Theory]
    [InlineData(null, "2025")]
    [InlineData("2024", "2024")]
    public async Task The_call_invokes_the_declared_nullable_overload(string? sent, string expected)
    {
        var script = new OperationScript();
        var context = OperationCallFixture.Context(script, ArgumentRun.User);
        var method = OperationCallFixture.Find(Built.Value, "Reports_Get");
        Assert.NotNull(method);

        var result = await (Task<CallResult>)method.Invoke(
            null, [context, new OperationRequest(Values(sent), null), CancellationToken.None])!;

        Assert.Equal(CallStatus.Ok, result.Status);
        Assert.Equal(["annual " + expected, "action"], script.Log);
    }

    [Fact]
    public async Task The_individual_report_route_still_invokes_its_own_overload()
    {
        var script = new OperationScript();
        var context = OperationCallFixture.Context(script, ArgumentRun.User);
        context.Request.RouteValues["id"] = "17";

        var response = await OperationCallFixture.Rest(
            Built.Value, "/api/v1/reports/item/{id}", context);

        Assert.Equal(200, response.StatusCode);
        Assert.Equal(["item 17", "action"], script.Log);
    }

    private static Dictionary<string, StringValues> Values(string? sent)
    {
        var values = new Dictionary<string, StringValues>();
        if (sent is not null) values.Add("year", sent);
        return values;
    }
}
