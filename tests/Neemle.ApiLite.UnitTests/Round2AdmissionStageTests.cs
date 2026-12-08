// Provenance: item APIL-60, pass FULL, round 2, exchange Q2 (proposal Q2-12).
#pragma warning disable xUnit2013, xUnit2000, xUnit1026

using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class Round2AdmissionStageTests
{
    private const string Args =
        "__sp, __id, __uid, " +
        "global::Neemle.ApiLite.McpTenancyClass.TenantFree, " +
        "null, null, null, null";

    private const string Correct =
        "if (await AdmitTenancy(" + Args +
        ") is { } __admission0) " +
        "{ return __admission0; }";

    private const string Incorrect =
        "if (await AdmitTenancy(" + Args +
        ") is { } __admission0) " +
        "{ return __admission1; }";

    [Fact]
    public void Commented_stage_cannot_validate_wrong_stage()
    {
        var source =
            "/*\n" + Correct + "\n*/\n" + Incorrect;

        Assert.Empty(
            McpAdmissionStageEmissionTests.StageLine
                .Matches(source));
    }

    [Fact]
    public void Raw_string_cannot_validate_wrong_stage()
    {
        var source =
            "var decoy = \"\"\"\n" +
            Correct +
            "\n\"\"\";\n" +
            Incorrect;

        Assert.Empty(
            McpAdmissionStageEmissionTests.StageLine
                .Matches(source));
    }

    [Fact]
    public void Commented_duplicate_is_not_another_stage()
    {
        var source =
            "/*\n" + Correct + "\n*/\n" + Correct;

        Assert.Single(
            McpAdmissionStageEmissionTests.StageLine
                .Matches(source));
    }
}
