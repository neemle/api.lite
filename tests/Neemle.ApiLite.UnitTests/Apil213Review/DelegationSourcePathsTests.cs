// Reviewer test source: APIL-213, section 803 FULL pass, round 1.
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class DelegationSourcePathsTests
{
    [Fact]
    public void DelegationSourcePathsUseForwardSlashes()
    {
        var method = typeof(DelegationBoundaryTests).GetMethod(
            "Sources", BindingFlags.NonPublic | BindingFlags.Static)!;
        var files = ((IEnumerable<string>)method.Invoke(
            null, ["src/Neemle.ApiLite.Runtime", new[] { "*.cs" }])!).ToArray();

        Assert.NotEmpty(files);
        Assert.All(files, file => Assert.DoesNotContain("\\", file));
    }
}
