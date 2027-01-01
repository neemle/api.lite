using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class RequestShapeGatedTokenTests
{
    private const string Source = """
        #nullable enable
        using System;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Declarations;

        [assembly: ApiLiteModel("tenantId", typeof(Guid), typeof(Shapes.Access), Reach = nameof(Shapes.Access.Reach))]

        namespace Shapes
        {
            public sealed class Access
            {
                public Task<bool> Reach(Guid caller, Guid id) => Task.FromResult(true);
            }

            public sealed record Line(string Label);
            public sealed record Named(string TenantId, string Label);

            [ApiController("wire")]
            public sealed class Actions
            {
                [Authorize] [Get("t/{tenantId}/ping")] public Task<IResult> Ping(HttpContext context) => null!;
                [Authorize] [Delete("t/{tenantId}/cache")] public Task<IResult> Clear() => null!;
                [Authorize] [Post("t/{tenantId}/notes/{noteId}")]
                public Task<Outcome<Line>> Write(Guid noteId, Line line) => null!;
                [Get("t/{tenantId}/me")] public Task<IResult> Caller([CurrentUser] Guid tenantId) => null!;
                [Authorize] [Get("t/{tenantId}/taken")] public Task<IResult> Taken(Guid TenantId) => null!;
                [Get("t/{tenantId}/open")] public Task<IResult> Open(HttpContext context) => null!;
                [Authorize] [Get("plain/{other}/ping")] public Task<IResult> Plain() => null!;
                [Authorize] [Post("t/{tenantId}/named")] public Task<Outcome<Line>> Clash(Named named) => null!;
            }

            [Authorize]
            [ApiController("skipping", SkipResourceGates = true)]
            public sealed class Skipping
            {
                [Get("t/{tenantId}/ping")] public Task<IResult> Ping() => null!;
            }
        }
        """;

    private static readonly CSharpCompilation Compilation =
        GeneratorCompileHarness.Compile("RequestShapeTokenFixture", Source, McpGoldenReferences.All());

    [Theory(DisplayName = "[APIL-269] AC1 AC2 a route token the model gate reads and no parameter takes is a route "
        + "field, whether a caller parameter has its name or not")]
    [InlineData("Ping")]
    [InlineData("Clear")]
    [InlineData("Caller")]
    public void A_gated_token_is_a_field(string action)
    {
        var shape = RequestShapeFixture.Read(Compilation, action);

        Assert.Equal(["tenantId Route tenantId"], RequestShapeFixture.Spelt(shape));
        var field = Assert.Single(shape.Fields);
        Assert.Null(field.Parameter);
        Assert.Equal("global::System.Guid", field.IdType);
        Assert.Empty(shape.Reasons);
    }

    [Fact(DisplayName = "[APIL-269] AC1 the token field stands before the fields of the parameters")]
    public void A_gated_token_comes_first()
    {
        var shape = RequestShapeFixture.Read(Compilation, "Write");

        Assert.Equal(
            ["tenantId Route tenantId", "noteId Route noteId", "label Body label"],
            RequestShapeFixture.Spelt(shape));
        Assert.Null(shape.Fields[1].IdType);
    }

    [Fact(DisplayName = "[APIL-269] AC1 a token a route parameter takes, in any case, gets no second field")]
    public void A_taken_token_is_the_parameter()
    {
        var shape = RequestShapeFixture.Read(Compilation, "Taken");

        Assert.Equal(["TenantId Route TenantId"], RequestShapeFixture.Spelt(shape));
        Assert.Empty(shape.Reasons);
    }

    [Theory(DisplayName = "[APIL-269] AC1 a token no model gate reads is no field: no authentication, no declared "
        + "model")]
    [InlineData("Open")]
    [InlineData("Plain")]
    public void A_token_that_is_not_gated_is_no_field(string action)
    {
        var shape = RequestShapeFixture.Read(Compilation, action);

        Assert.Empty(shape.Fields);
    }

    [Fact(DisplayName = "[APIL-269] AC1 a controller that skips resource gates has no token field")]
    public void A_skipped_gate_adds_no_field()
    {
        var compilation = GeneratorCompileHarness.Compile(
            "RequestShapeSkipFixture",
            Source.Replace("class Skipping", "class Kept", StringComparison.Ordinal)
                .Replace("class Actions", "class Unused", StringComparison.Ordinal)
                .Replace("class Kept", "class Actions", StringComparison.Ordinal),
            McpGoldenReferences.All());

        Assert.Empty(RequestShapeFixture.Read(compilation, "Ping").Fields);
    }

    [Fact(DisplayName = "[APIL-269] AC3 a token field and a body member of one name are told with both sources")]
    public void A_token_field_takes_part_in_the_clash_check()
    {
        var shape = RequestShapeFixture.Read(Compilation, "Clash");

        Assert.Equal(
            ["tenantId: the route token 'tenantId' and the member 'tenantId' of the body parameter 'named' give one "
                + "name"],
            shape.Reasons.AsEnumerable());
    }
}
