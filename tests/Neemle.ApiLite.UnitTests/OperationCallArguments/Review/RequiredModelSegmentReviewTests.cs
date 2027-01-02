using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
[Trait("Review", "APIL-240 FULL 11")]
public sealed class RequiredModelSegmentReviewTests
{
    private const string Source = """
        #nullable enable
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Declarations;
        using Neemle.ApiLite.Tests;

        [assembly: ApiLiteModel("projectId", typeof(int), typeof(Shop.Access),
            Reach = nameof(Shop.Access.Project))]
        [assembly: ApiLiteModel("orgId", typeof(string), typeof(Shop.Access),
            Reach = nameof(Shop.Access.Org))]

        namespace Shop
        {
            public sealed class Access(OperationScript script)
            {
                public Task<bool> Project(Guid caller, int id)
                {
                    script.Log.Add("project " + id);
                    return Task.FromResult(false);
                }

                public Task<bool> Org(Guid caller, string id)
                {
                    script.Log.Add("org " + id);
                    return Task.FromResult(false);
                }
            }

            [Authorize]
            [ApiController("resources")]
            public sealed class Resources
            {
                [Grpc]
                [Get("projects/{projectId}")]
                public Task<Outcome<int>> Project(int projectId = 5) =>
                    OperationScript.Current.Answer(projectId);

                [Grpc]
                [Get("orgs/{orgId}")]
                public Task<Outcome<int>> Org(string orgId = "acme") =>
                    OperationScript.Current.Answer(1);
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
    [InlineData("Project", "projectId")]
    [InlineData("Org", "orgId")]
    public async Task A_missing_required_segment_is_refused_before_model_access(
        string action, string parameter)
    {
        var script = new OperationScript();
        var context = OperationCallFixture.Context(
            script, ArgumentRun.User,
            services => services.AddSingleton(Built.Value.GetType("Shop.Access", true)!));

        var result = await OperationCallFixture.Call(
            Built.Value, "Resources_" + action, context);

        Assert.Equal(CallStatus.BadRequest, result.Status);
        Assert.Equal($"route parameter '{parameter}' is required", result.Text);
        Assert.Empty(script.Log);
    }
}
