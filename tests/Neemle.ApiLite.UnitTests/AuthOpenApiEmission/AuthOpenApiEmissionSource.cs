using System.Text.Json;
using Neemle.ApiLite.Generator;

namespace Neemle.ApiLite.Tests;

internal static class AuthOpenApiEmissionSource
{
    private const string Controllers = """
        using System;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;

        namespace Emission;

        public sealed record Note(string Text);

        [ApiController]
        public sealed class Open
        {
            [Get("open/{id}")] public Task<IResult> Read(int id, string? q) => Task.FromResult(Results.Ok());
            [Post("open")] public Task<IResult> Write(Note body) => Task.FromResult(Results.Ok());
        }

        [ApiController]
        public sealed class Guarded
        {
            [Authorize] [Get("method")] public Task<IResult> Method() => Task.FromResult(Results.Ok());
            [RequirePermission("p")] [Post("permission")]
            public Task<IResult> Permission(Note body) => Task.FromResult(Results.Ok());
            [Delete("current")]
            public Task<IResult> Current([CurrentUser] Guid user) => Task.FromResult(Results.Ok());
        }

        [ApiController]
        [Authorize]
        public sealed class Owned
        {
            [Put("class")] public Task<IResult> Class() => Task.FromResult(Results.Ok());
        }
        """;

    private static readonly Lazy<ApiLiteModule> Built = new(() =>
    {
        var compilation = GeneratorCompileHarness.Compile(
            "AuthOpenApiEmission", Controllers, GeneratorCompileHarness.PlatformReferences());
        var run = GeneratorCompileHarness.Run(compilation, new OpenApiGenerator());
        return SecOpenApi.Module(GeneratorCompileHarness.EmitAndLoad(run));
    });

    internal static ApiLiteModule Module => Built.Value;

    internal static string Paths => Module.OpenApiPaths;

    internal static (string Path, string Verb, JsonElement Body)[] Operations(string paths)
    {
        using var document = JsonDocument.Parse("{" + paths + "}");
        return
        [
            .. document.RootElement.Clone().EnumerateObject()
                .SelectMany(p => p.Value.EnumerateObject().Select(o => (p.Name, o.Name, o.Value))),
        ];
    }
}
