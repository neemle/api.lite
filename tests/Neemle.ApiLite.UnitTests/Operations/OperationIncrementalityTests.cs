using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class OperationIncrementalityTests
{
    public static TheoryData<bool, string> Steps => new()
    {
        { false, ApiGenerator.ReadStep },
        { true, OpenApiGenerator.ReadStep },
    };

    [Theory(DisplayName = "[APIL-217] an edit elsewhere in the compilation leaves the read step cached for every "
        + "unchanged controller")]
    [MemberData(nameof(Steps))]
    public void An_unrelated_edit_keeps_the_read(bool openApi, string step)
    {
        var compilation = OperationFixture.Compile();
        var edited = compilation.AddSyntaxTrees(
            GeneratorCompileHarness.Parse("namespace Other { public sealed class Unrelated { } }"));

        var reasons = Rerun(openApi, step, compilation, edited);

        Assert.Equal(OperationFixture.Controllers.Length, reasons.Length);
        Assert.All(reasons, r => Assert.True(
            r is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged, $"the read step: {r}"));
    }

    [Theory(DisplayName = "[APIL-217] an edit of one action's route changes the read of its controller alone")]
    [MemberData(nameof(Steps))]
    public void A_changed_action_is_read_anew(bool openApi, string step)
    {
        var compilation = OperationFixture.Compile();
        var edited = compilation.ReplaceSyntaxTree(
            compilation.SyntaxTrees.Single(),
            GeneratorCompileHarness.Parse(OperationFixture.Source.Replace(
                "[Get(\"me\")]", "[Get(\"myself\")]", StringComparison.Ordinal)));

        var reasons = Rerun(openApi, step, compilation, edited);

        Assert.Single(reasons, r => r == IncrementalStepRunReason.Modified);
        Assert.Equal(OperationFixture.Controllers.Length, reasons.Length);
    }

    private static IncrementalStepRunReason[] Rerun(
        bool openApi, string step, CSharpCompilation first, CSharpCompilation second)
    {
        IIncrementalGenerator generator = openApi ? new OpenApiGenerator() : new ApiGenerator();
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            new[] { generator.AsSourceGenerator() },
            optionsProvider: BuildProperties.None,
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, true));

        driver = driver.RunGenerators(first);
        driver = driver.RunGenerators(second);

        var result = Assert.Single(driver.GetRunResult().Results);
        Assert.Null(result.Exception);
        return [.. result.TrackedSteps[step].SelectMany(s => s.Outputs).Select(o => o.Reason)];
    }
}
