// Reviewer test source: APIL-213, section 803 FULL pass, round 2.
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class ImageReferenceSignatureTests
{
    [Fact]
    public void ImageReferenceRetainsItsOriginalSignature()
    {
        var method = typeof(GeneratorCompileHarness).GetMethod(
            "ImageReference",
            new[] { typeof(CSharpCompilation) });

        Assert.NotNull(method);
    }
}
