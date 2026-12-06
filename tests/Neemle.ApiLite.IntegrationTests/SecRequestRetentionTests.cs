using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.EndpointRuntimeHarness;

namespace Neemle.ApiLite.Tests;

// Rulebook 701.4, memory: a generated endpoint builds its controller and resolves its dependencies for each request
// and keeps nothing of them. After a burst of requests, the controllers' dependencies and the requests' own state
// (the facts a gate deposits) must be collectable: no static, cache or listener holds them. The application's service
// provider and its mapped endpoints stay alive until after the check, so a retention by either would show.
[Trait("Layer", "Integration")]
public sealed class SecRequestRetentionTests
{
    private const string Source = """
        using System;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Tests;

        namespace SecRetention;

        [ApiController("tracked")]
        public sealed class TrackedController(SecTracked dependency)
        {
            [Get("")]
            public Task<IResult> Get([CurrentUser] Guid userId) =>
                Task.FromResult(Results.Text("ran:" + (dependency is not null), "text/plain"));
        }
        """;

    private static readonly Lazy<Assembly> Loaded = new(() => Build("SecRetention", Source).Load());

    [Fact(DisplayName = "[SEC][UC-001] after many requests the controllers' dependencies and the requests' state are "
                        + "collectable: a generated endpoint retains nothing per request")]
    public async Task A_generated_endpoint_retains_nothing_per_request()
    {
        var (facts, alive) = await Burst(40);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        Assert.Equal(40, SecTracked.Instances.Count);
        Assert.All(SecTracked.Instances, held => Assert.False(held.IsAlive, "a controller dependency is still held"));
        Assert.All(facts, fact => Assert.False(fact.IsAlive, "a request's facts are still held"));
        GC.KeepAlive(alive);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<(List<WeakReference> Facts, object[] Alive)> Burst(int requests)
    {
        lock (SecTracked.Instances) SecTracked.Instances.Clear();
        var services = BaseServices("11111111-1111-1111-1111-111111111111");
        services.AddTransient<SecTracked>();
        var provider = services.BuildServiceProvider();
        var facts = new List<WeakReference>();
        var endpoints = SecEndpoints.Map(Loaded.Value, provider);
        for (var i = 0; i < requests; i++)
        {
            var response = await SecEndpoints.SendAsync(
                Loaded.Value, provider, "GET", "/api/v1/tracked", new SecEndpoints.Input(Endpoints: endpoints));
            Assert.Equal("ran:True", response.Text);
            facts.Add(new WeakReference(response.Facts));
        }

        return (facts, [provider, endpoints]);
    }
}
