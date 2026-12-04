using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-54, the runtime half of the contract for a MATERIALIZED peer (PackCheck consumer H is the build half). A peer
// that writes its members as plain source before the compiler leaves the ApiLite generators nothing to miss: the
// member is in the compilation they read, so the endpoint reads it from the JSON request, refuses an empty value its
// [Required] rule names, and writes it back. The peer text is the PeerTestDoubles one (the same text a generator
// double would add), put into the compilation as an ordinary tree before any generator runs.
[Trait("Layer", "Unit")]
public sealed class MaterializedPeerRuntimeTests
{
    private const string Source = """
        using System.Threading.Tasks;
        using Neemle.ApiLite;

        namespace Wire
        {
            [ApiController("rows")]
            public sealed class RowsController
            {
                [Post("")]
                public Task<Outcome<Body>> Echo(Body body) => Task.FromResult(Outcome<Body>.Ok(body));
            }

            public partial class Body
            {
                public string? Name { get; set; }
            }
        }
        """;

    private static readonly PeerMember Added =
        new("Wire", "Body", "Added", "string?", "[Neemle.ApiLite.Validation.Required]");

    private static Assembly Build(bool withPeer)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "MaterializedPeer", Source, GeneratorCompileHarness.PlatformReferences());
        if (withPeer) compilation = PeerTestDoubles.Materialize(compilation, Added);
        var run = GeneratorCompileHarness.Run(
            compilation, BuildProperties.None, new ApiGenerator(), new ValidationGenerator(), new JsonCodecGenerator());
        EndpointRuntimeHarness.AssertNoErrors("generator", run.Diagnostics);
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        return assembly;
    }

    private static readonly Lazy<Assembly> WithPeer = new(() => Build(true));
    private static readonly Lazy<Assembly> WithoutPeer = new(() => Build(false));

    private static async Task<EndpointRuntimeHarness.Captured> Post(Assembly assembly, string json)
    {
        var sp = EndpointRuntimeHarness.BaseServices(null).BuildServiceProvider();
        var endpoint = EndpointRuntimeHarness.EndpointFor(assembly, "/api/v1/rows", sp, 1);
        return await EndpointRuntimeHarness.InvokeAsync(endpoint, sp, new Dictionary<string, string>(), ctx =>
        {
            ctx.Request.Method = "POST";
            ctx.Request.ContentType = "application/json";
            ctx.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(json));
        });
    }

    [Fact(DisplayName = "a member a peer materialized as source is read from the JSON request and written back")]
    public async Task The_member_is_read_and_written_back()
    {
        var answer = await Post(WithPeer.Value, """{"name":"n","added":"x"}""");

        Assert.Equal(200, answer.StatusCode);
        Assert.Equal("""{"name":"n","added":"x"}""", answer.Text);
    }

    [Theory(DisplayName = "an empty or absent value of the materialized member is refused with 400")]
    [InlineData("""{"name":"n","added":""}""")]
    [InlineData("""{"name":"n"}""")]
    public async Task An_empty_value_is_refused(string json)
    {
        var answer = await Post(WithPeer.Value, json);

        Assert.Equal(400, answer.StatusCode);
    }

    [Fact(DisplayName = "without the peer's file the same request is answered without the member, so the three "
                        + "answers above are about the member and not about the fixture")]
    public async Task Without_the_peer_the_member_is_unknown()
    {
        var answer = await Post(WithoutPeer.Value, """{"name":"n","added":"x"}""");

        Assert.Equal(200, answer.StatusCode);
        Assert.Equal("""{"name":"n"}""", answer.Text);
    }
}
