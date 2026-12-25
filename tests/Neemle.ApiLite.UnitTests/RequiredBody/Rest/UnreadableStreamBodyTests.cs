using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class UnreadableStreamBodyTests
{
    private const string Source = """
        using System;
        using System.Text.Json;
        using System.Text.Json.Serialization;
        using System.Text.Json.Serialization.Metadata;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;

        namespace Corrupt
        {
            public sealed record Named(string Name);

            public sealed record Free(string? Name = null);

            [JsonSerializable(typeof(Named))]
            [JsonSerializable(typeof(Free))]
            public sealed class CorruptJson() : JsonSerializerContext(null)
            {
                private static readonly JsonSerializerOptions Web = new()
                {
                    PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                    TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
                };

                public static CorruptJson Default { get; } = new();

                protected override JsonSerializerOptions? GeneratedSerializerOptions => null;

                public override JsonTypeInfo? GetTypeInfo(Type type) => Web.GetTypeInfo(type);

                public JsonTypeInfo<Named> Named => (JsonTypeInfo<Named>)Web.GetTypeInfo(typeof(Named));

                public JsonTypeInfo<Free> Free => (JsonTypeInfo<Free>)Web.GetTypeInfo(typeof(Free));
            }

            [ApiController("streams")]
            public sealed class StreamsController
            {
                [Post("named")] public Task<IResult> One(Named body) => Task.FromResult(Results.Text("ran"));

                [Post("free")] public Task<IResult> Two(Free body) => Task.FromResult(Results.Text("ran"));
            }
        }
        """;

    private static Assembly Build(string mode)
    {
        var properties = new BuildProperties(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["build_property.ApiLiteJson"] = mode,
        });
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("Corrupt_" + mode, Source, GeneratorCompileHarness.PlatformReferences()),
            properties, new ApiGenerator(), new JsonCodecGenerator());
        EndpointRuntimeHarness.AssertNoErrors(mode, run.Diagnostics);
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        return assembly;
    }

    private static HttpContext Context()
    {
        var context = new DefaultHttpContext();
        context.Request.Body = new CorruptTail();
        return context;
    }

    [Theory(DisplayName = "[SEC][APIL-211 AC17] a body its stream cannot give answers 400 invalid JSON body under both "
                          + "JSON modes, whether or not a member is required")]
    [InlineData("jsonlite", "named")]
    [InlineData("jsonlite", "free")]
    [InlineData("stj", "named")]
    [InlineData("stj", "free")]
    public async Task A_rest_body_that_cannot_be_read_is_refused(string mode, string route)
    {
        var assembly = Build(mode);
        var services = EndpointRuntimeHarness.BaseServices(null).BuildServiceProvider();
        var endpoint = EndpointRuntimeHarness.EndpointFor(assembly, "/api/v1/streams/" + route, services, 2);

        var answer = await EndpointRuntimeHarness.InvokeAsync(
            endpoint, services, new Dictionary<string, string>(), context =>
            {
                context.Request.Method = "POST";
                context.Request.ContentType = "application/json";
                context.Request.Body = new CorruptTail();
            });

        Assert.Equal((400, """{"error":"invalid JSON body"}"""), (answer.StatusCode, answer.Text));
    }

    [Fact(DisplayName = "[SEC][APIL-211 AC17] an MCP body its stream cannot give is a parse error")]
    public async Task An_mcp_body_that_cannot_be_read_is_a_parse_error()
    {
        var result = await McpJsonRpc.ServeAsync(Context(), (_, _, _) => Task.FromResult("ran"));

        var text = Assert.IsType<ContentHttpResult>(result).ResponseContent!;
        Assert.Contains("\"code\":-32700", text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][APIL-211 AC17] the MCP era peek takes a body its stream cannot give as no document and "
                        + "raises nothing")]
    public async Task The_era_peek_raises_nothing()
    {
        using var peek = await McpEraPeek.ReadAsync(Context());

        peek.ThrowIfReadFailed();
        Assert.Null(peek.Document);
    }

    [Fact(DisplayName = "[SEC][APIL-211 AC17] the search for a required member leaves no part of such a body to read")]
    public async Task The_search_leaves_no_part_of_the_body()
    {
        var request = Context().Request;

        var found = await RequiredBody.FindAsync(request, """[{"name":[3,-1]}]""", false);

        Assert.Null(found);
        Assert.Equal(0, request.Body.Length);
    }

    private sealed class CorruptTail : Stream
    {
        private bool sent;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (sent) throw new InvalidDataException("The archive entry was compressed using an unsupported method.");
            sent = true;
            var head = Encoding.UTF8.GetBytes("""{"name":"a"}""");
            head.CopyTo(buffer);
            return ValueTask.FromResult(head.Length);
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
