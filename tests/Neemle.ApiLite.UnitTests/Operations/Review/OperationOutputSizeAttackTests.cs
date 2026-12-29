// Reviewer-authored test, admitted unchanged. Provenance: item APIL-217, pass FULL, round 2.
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class OperationOutputSizeAttackTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_unrelated_method_body_does_not_change_generated_sources(bool openApi)
    {
        var source = OperationFixture.Source.Replace(
            "public void NotAnAction() { }",
            "public void NotAnAction() { var unused = 42; }",
            StringComparison.Ordinal);
        var first = OperationFixture.Compile();
        var second = OperationFixture.Compile(source);
        IIncrementalGenerator generator = openApi ? new OpenApiGenerator() : new ApiGenerator();
        var before = GeneratorCompileHarness.Run(first, generator);
        var after = GeneratorCompileHarness.Run(second, generator);
        var left = Assert.Single(before.Result.Results);
        var right = Assert.Single(after.Result.Results);

        Assert.Null(left.Exception);
        Assert.Null(right.Exception);
        Assert.NotEmpty(left.GeneratedSources);
        Assert.Equal(
            left.GeneratedSources.OrderBy(s => s.HintName).Select(s => (s.HintName, s.SourceText.ToString())),
            right.GeneratedSources.OrderBy(s => s.HintName).Select(s => (s.HintName, s.SourceText.ToString())));
    }
}
