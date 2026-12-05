using System;
using System.Linq;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class NullableRequiredValueAttackTests
{
    [Theory]
    [InlineData("bool?")]
    [InlineData("State?")]
    [InlineData("DateOnly?")]
    public void A_checked_body_refuses_an_absent_required_nullable_value(
        string propertyType)
    {
        var compilation = GeneratorCompileHarness.Compile("NullableRule", $$"""
            using System;
            using System.Threading.Tasks;
            using Neemle.ApiLite;
            using Neemle.ApiLite.Validation;
            namespace Probe;
            public enum State { Ready = 1 }
            public sealed class Body
            {
                [Required] public Guid Anchor { get; set; }
                [Required] public {{propertyType}} Choice { get; set; }
            }
            [ApiController("probe")]
            public sealed class Controller
            {
                [Post("")]
                public Task<Outcome<int>> Create(Body body) =>
                    Task.FromResult(Outcome<int>.Ok(1));
            }
            """, GeneratorCompileHarness.PlatformReferences());
        Assert.Empty(compilation.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error));
        var controller = ApiGenerator.ReadController(
            compilation.GetTypeByMetadataName("Probe.Controller")!);
        Assert.True(Assert.Single(Assert.Single(controller.Actions).Params)
            .Validate);

        var run = GeneratorCompileHarness.Run(
            compilation, new ValidationGenerator());
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        var type = assembly.GetType("Probe.Body")!;
        var body = Activator.CreateInstance(type)!;
        type.GetProperty("Anchor")!.SetValue(body, Guid.NewGuid());
        var validate = assembly.GetType(
            "Neemle.ApiLite.Validation.GeneratedValidation")!
            .GetMethod("Validate", new[] { type })!;
        Assert.Equal("Choice is required",
            (string?)validate.Invoke(null, new[] { body }));
    }
}
