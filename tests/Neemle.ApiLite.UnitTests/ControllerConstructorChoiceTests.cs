using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-178 (QA finding F2, mutant P1): the endpoints call the public constructor with the MOST parameters. No test
// had two public constructors, so taking the one with the fewest (OrderBy for OrderByDescending in
// ApiGenerator.PublicConstructor) left every test green and the gate at 100%.
[Trait("Layer", "Unit")]
public sealed class ControllerConstructorChoiceTests
{
    private const string Header = """
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        namespace A
        {
            public sealed class Store { }
            public sealed class Extra { }
            public sealed class Third { }

        """;

    private const string Footer = "\n}\n";

    // The label, the constructors as written, and the dependency only the longest of them takes.
    public static TheoryData<string, string, string> Declarations => new()
    {
        { "the longer constructor first", "public Pair(Store a, Extra b) { }\n        public Pair(Store a) { }",
          "A.Extra" },
        { "the shorter constructor first", "public Pair(Store a) { }\n        public Pair(Store a, Extra b) { }",
          "A.Extra" },
        { "three, the longest in the middle",
          "public Pair(Store a) { }\n        public Pair(Store a, Extra b, Third c) { }\n"
          + "        public Pair(Store a, Extra b) { }",
          "A.Third" },
    };

    [Theory(DisplayName = "a controller with several public constructors is built through the one with the most "
                          + "parameters, in the endpoints and in the registration seam")]
    [MemberData(nameof(Declarations))]
    public void The_constructor_with_the_most_parameters_is_called(
        string label, string constructors, string onlyTheLongest)
    {
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile(
                "CtorChoice_" + Guid.NewGuid().ToString("N"),
                Header + $$"""
                    [ApiController("pair")]
                    public sealed class Pair
                    {
                        {{constructors}}
                        [Get("x")] public Task X() => Task.CompletedTask;
                    }
                    """ + Footer,
                GeneratorCompileHarness.ShippedReferences()),
            new ApiGenerator(), new RegistrationGenerator());

        Assert.All(run.Result.Results, r => Assert.Null(r.Exception));
        var endpoints = GeneratorCompileHarness.Flat(run.Text("Endpoints.g.cs"));
        var registration = GeneratorCompileHarness.Flat(run.Text(RegistrationGenerator.Hint));
        Assert.True(endpoints.Contains(onlyTheLongest, StringComparison.Ordinal), label + ": endpoints");
        Assert.True(registration.Contains(onlyTheLongest, StringComparison.Ordinal), label + ": registration");
        Assert.DoesNotContain(run.Diagnostics, d => d.Id == "APILITE050");
    }
}
