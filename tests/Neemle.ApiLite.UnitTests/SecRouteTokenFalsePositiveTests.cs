// APIL-19 FULL round 1 (reviewer artifact): section 803 provenance, placed unchanged but for path and namespace.
using System;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class SecRouteTokenFalsePositiveTests
{
    private const string Usings =
        "using System; " +
        "using System.Threading.Tasks; " +
        "using Microsoft.AspNetCore.Http; " +
        "using Neemle.ApiLite; ";

    [Theory]
    [InlineData("things/{tenantId-extra}")]
    [InlineData("things/{tenantId.other}")]
    [InlineData("things/{scopeId-extra}")]
    public void Open_route_is_not_rejected_for_an_invented_token(string route)
    {
        Assert.Single(RoutePatternFactory.Parse(route).Parameters);

        var run = Compile(route, "");

        Assert.DoesNotContain(run.Diagnostics, d => d.Id == "APILITE040");

        Assert.DoesNotContain(run.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
    }

    [Theory]
    [InlineData("things/{tenantId-extra}", "CanAccessTenant")]
    [InlineData("things/{tenantId.other}", "CanAccessTenant")]
    [InlineData("things/{scopeId-extra}", "CanAccessScope")]
    public void Authorized_route_has_no_hook_for_an_invented_token(string route, string hook)
    {
        Assert.Single(RoutePatternFactory.Parse(route).Parameters);

        var run = Compile(route, "[Authorize] ");

        Assert.DoesNotContain(run.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);

        Assert.DoesNotContain(hook, run.Text("ApiLite.Endpoints.g.cs"), StringComparison.Ordinal);
    }

    private static GeneratorCompileHarness.Outcome Compile(string route, string authorization)
    {
        var source =
            Usings +
            "[ApiController(\"" + route + "\")] " +
            "public class C { [Get(\"\")] " +
            authorization +
            "public Task<IResult> List() => " +
            "Task.FromResult(Results.Ok()); }";

        return GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile(
                "SecRouteTokenFalsePositive",
                source,
                GeneratorCompileHarness.PlatformReferences()),
            new ApiGenerator());
    }
}
