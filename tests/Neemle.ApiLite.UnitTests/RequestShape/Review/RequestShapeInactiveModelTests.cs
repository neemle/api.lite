// Section 803 FULL review, APIL-269, round 3 (F2). The source is the reviewer's, unchanged but for this header.
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class RequestShapeInactiveModelTests
{
    private const string Source = """
        #nullable enable
        using System;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Declarations;

        [assembly: ApiLiteModel("tenantId", typeof(Guid),
            typeof(Shapes.TenantAccess))]

        namespace Shapes
        {
            public sealed class TenantAccess
            {
            }

            public sealed record Update(string TenantId, string Label);

            [ApiController("wire")]
            public sealed class Actions
            {
                [Authorize]
                [Post("tenants/{tenantId}/update")]
                public Task<Outcome<Update>> Save(Update update) => null!;
            }
        }
        """;

    [Fact]
    public void An_inactive_model_hook_cannot_create_a_body_name_clash()
    {
        var compilation = GeneratorCompileHarness.Compile(
            "RequestShapeInactiveModel",
            Source,
            McpGoldenReferences.All());

        var declarations = ModelDeclarations.Read(compilation);
        Assert.Empty(declarations.Problems);
        Assert.Single(declarations.Models);

        var shape = RequestShapeFixture.Read(compilation, "Save");

        Assert.Empty(shape.Reasons);
        Assert.Equal(
            ["tenantId Body tenantId", "label Body label"],
            RequestShapeFixture.Spelt(shape));
    }
}
