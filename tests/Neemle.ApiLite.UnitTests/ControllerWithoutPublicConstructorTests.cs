using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-20: a controller no public constructor of which exists cannot be built by the generated endpoints. The two
// generators that read a controller used to take the first public constructor of an empty sequence and fail with an
// InvalidOperationException (a generator failure, CS8785, with no word on which class was the cause). They now report
// APILITE050 on the class, emit nothing for it and carry on with the controllers that can be built.
[Trait("Layer", "Unit")]
public sealed class ControllerWithoutPublicConstructorTests
{
    private const string Header = """
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        namespace A
        {
            public sealed class Store { }

        """;

    private const string Footer = "\n}\n";

    private const string Healthy = """
            [ApiController("healthy")]
            public sealed class Healthy(Store store)
            {
                [Get("ok")] public Task Ok() => Task.CompletedTask;
            }
        """;

    private static GeneratorCompileHarness.Outcome Run(string controllers) =>
        GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile(
                "NoCtor_" + Guid.NewGuid().ToString("N"), Header + controllers + Footer,
                GeneratorCompileHarness.ShippedReferences()),
            new ApiGenerator(), new RegistrationGenerator());

    public static TheoryData<string, string> Unconstructible => new()
    {
        { "a private constructor", "private Broken() { }" },
        { "a protected constructor", "protected Broken() { }" },
        { "an internal constructor", "internal Broken() { }" },
        { "a private constructor with dependencies", "private Broken(Store store) { }" },
    };

    [Theory(DisplayName = "a controller whose constructors are not public is reported with APILITE050 on the class and "
                          + "neither generator fails")]
    [MemberData(nameof(Unconstructible))]
    public void The_class_is_reported_not_thrown_on(string label, string constructor)
    {
        var run = Run($$"""
            [ApiController("broken")]
            public sealed class Broken
            {
                {{constructor}}
                [Get("x")] public Task X() => Task.CompletedTask;
            }
            """);

        Assert.True(run.Result.Results.All(r => r.Exception is null), label + ": a generator failed: "
            + string.Join("; ", run.Result.Results.Select(r => r.Exception?.Message)));
        var report = Assert.Single(run.Diagnostics, d => d.Id == "APILITE050");
        Assert.Equal(DiagnosticSeverity.Error, report.Severity);
        Assert.Contains("A.Broken", report.GetMessage());
        Assert.Equal("Broken", report.Location.SourceTree!.ToString().Substring(
            report.Location.SourceSpan.Start, report.Location.SourceSpan.Length));
    }

    [Fact(DisplayName = "a static class carrying [ApiController] has no instance constructor and is reported the same way")]
    public void A_static_class_is_reported()
    {
        var run = Run("""
            [ApiController("broken")]
            public static class Broken
            {
                [Get("x")] public static Task X() => Task.CompletedTask;
            }
            """);

        Assert.All(run.Result.Results, r => Assert.Null(r.Exception));
        Assert.Single(run.Diagnostics, d => d.Id == "APILITE050");
    }

    [Fact(DisplayName = "the other controllers are still emitted and registered, and nothing is emitted for the one that "
                        + "cannot be built")]
    public void Siblings_are_unaffected()
    {
        var run = Run("""
            [ApiController("broken")]
            public sealed class Broken
            {
                private Broken() { }
                [Get("x")] public Task X() => Task.CompletedTask;
            }
            """ + "\n" + Healthy);

        Assert.All(run.Result.Results, r => Assert.Null(r.Exception));
        var endpoints = run.Text("Endpoints.g.cs");
        var registration = GeneratorCompileHarness.Flat(run.Text(RegistrationGenerator.Hint));
        Assert.Contains("healthy/ok", endpoints);
        Assert.DoesNotContain("broken", endpoints);
        Assert.Contains("Healthy (constructor)", registration);
        Assert.DoesNotContain("Broken", registration);
    }

    [Fact(DisplayName = "a controller with a public constructor, the shipped case, raises no APILITE050")]
    public void A_buildable_controller_is_not_reported()
    {
        var run = Run(Healthy);

        Assert.All(run.Result.Results, r => Assert.Null(r.Exception));
        Assert.DoesNotContain(run.Diagnostics, d => d.Id == "APILITE050");
    }

    [Fact(DisplayName = "a controller with a public and a non-public constructor is built through the public one")]
    public void A_public_constructor_beside_a_private_one_is_enough()
    {
        var run = Run("""
            [ApiController("mixed")]
            public sealed class Mixed
            {
                private Mixed(Store a, Store b) { }
                public Mixed(Store a) { }
                [Get("x")] public Task X() => Task.CompletedTask;
            }
            """);

        Assert.All(run.Result.Results, r => Assert.Null(r.Exception));
        Assert.DoesNotContain(run.Diagnostics, d => d.Id == "APILITE050");
        Assert.Contains("mixed/x", run.Text("Endpoints.g.cs"));
    }
}
