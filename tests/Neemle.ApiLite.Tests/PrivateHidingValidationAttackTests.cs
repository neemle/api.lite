// Provenance: item APIL-60, pass FULL, round 2
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class PrivateHidingValidationAttackTests
{
    [Fact]
    public async Task Private_field_does_not_remove_a_readable_base_required_rule()
    {
        var compilation = GeneratorCompileHarness.Compile("PrivateHiding", """
            using System;
            using System.Threading.Tasks;
            using Microsoft.AspNetCore.Http;
            using Neemle.ApiLite;
            using Neemle.ApiLite.Validation;

            namespace PrivateHiding;

            public class Base
            {
                [Required] public string? Name { get; set; }
            }

            public sealed class Payload : Base
            {
                private new int Name = 42;
                public int ReadShadow() => Name;
                [Required] public Guid Id { get; set; }
            }

            // Proves the inherited property remains readable outside Payload.
            public static class Lookup
            {
                public static string? Read(Payload value) => value.Name;
            }

            [ApiController("shadow")]
            public sealed class Controller
            {
                [Post("create")]
                public Task<IResult> Create(Payload body) =>
                    Task.FromResult<IResult>(Results.NoContent());
            }
            """, GeneratorCompileHarness.PlatformReferences());

        Assert.Empty(compilation.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error));

        var run = GeneratorCompileHarness.Run(compilation,
            new ApiGenerator(), new ValidationGenerator(),
            new JsonCodecGenerator());

        Assert.All(run.Result.Results, r => Assert.Null(r.Exception));
        Assert.Contains("GeneratedValidation.Validate(",
            run.Text("ApiLite.Endpoints.g.cs"));

        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        RuntimeHelpers.RunModuleConstructor(
            assembly.ManifestModule.ModuleHandle);

        using var services = EndpointRuntimeHarness.BaseServices(null)
            .BuildServiceProvider();
        var endpoint = EndpointRuntimeHarness.EndpointFor(
            assembly, "/api/v1/shadow/create", services, 1);

        var answer = await EndpointRuntimeHarness.InvokeAsync(
            endpoint, services, new Dictionary<string, string>(), ctx =>
            {
                ctx.Request.Method = "POST";
                ctx.Request.ContentType = "application/json";
                ctx.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(
                    """{"id":"0b4f8c55-2d1c-4c7a-9a35-6f2f9d2a7e11"}"""));
            });

        // Current code is expected to return 204.
        Assert.Equal(400, answer.StatusCode);
        Assert.Equal("""{"error":"Name is required"}""", answer.Text);
    }
}
