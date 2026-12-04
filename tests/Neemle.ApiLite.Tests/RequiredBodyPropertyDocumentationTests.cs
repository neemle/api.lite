// Provenance: APIL-1 FULL round 1.
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class RequiredBodyPropertyDocumentationTests
{
    [Fact]
    public void Required_guid_body_property_enables_endpoint_validation()
    {
        const string source = """
            using System;
            using System.Threading.Tasks;
            using Neemle.ApiLite;
            using Neemle.ApiLite.Validation;

            namespace RequiredBodyProbe;

            public sealed record Payload([property: Required] Guid Id);

            [ApiController("items")]
            public sealed class ItemsController
            {
                [Post("")]
                public Task<Outcome<Payload>> Create(Payload body) =>
                    Task.FromResult(Outcome<Payload>.Ok(body));
            }
            """;

        var compilation = GeneratorCompileHarness.Compile(
            "RequiredBodyProbe", source,
            GeneratorCompileHarness.ShippedReferences());

        Assert.DoesNotContain(compilation.GetDiagnostics(),
            d => d.Severity == DiagnosticSeverity.Error);

        var validators = GeneratorCompileHarness.Run(
            compilation, new ValidationGenerator());
        Assert.Contains("Id is required",
            validators.Text("ApiLite.Validators.g.cs"));

        var controller = ApiGenerator.ReadController(
            compilation.GetTypeByMetadataName(
                "RequiredBodyProbe.ItemsController")!);
        var body = Assert.Single(Assert.Single(controller.Actions).Params);

        Assert.Equal("body", body.Kind);
        Assert.True(body.Validate,
            "The REST endpoint must invoke the Required-property validator.");
    }
}
