using System.Text.Json;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class MarkedMemberOpenApiTests
{
    private const string Source = """
        #nullable enable
        using System.Collections.Generic;
        using System.Text.Json.Serialization;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;
        namespace Marked
        {
            public sealed class Line
            {
                [JsonRequired] public int? Count { get; set; }
                public string? Free { get; set; }
            }

            public sealed class Order
            {
                [JsonRequired] public string? Note { get; set; }
                public IReadOnlyList<Line>? Lines { get; set; }
            }

            [ApiController("orders")]
            public sealed class OrdersController
            {
                [Post("")]
                public Task<IResult> Take(Order order) => Task.FromResult(Results.Ok());
            }
        }
        """;

    [Fact(DisplayName = "[APIL-217] the OpenAPI document lists a marked nullable member of a body and of an element "
        + "record as required")]
    public void A_marked_nullable_member_is_required()
    {
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("Marked", Source, GeneratorCompileHarness.PlatformReferences()),
            new ApiGenerator(), new JsonCodecGenerator(), new OpenApiGenerator());

        using var document = JsonDocument.Parse(SecOpenApi.Document(GeneratorCompileHarness.EmitAndLoad(run)));
        string[] Required(string schema) => [.. document.RootElement.GetProperty("components")
            .GetProperty("schemas").GetProperty(schema).GetProperty("required")
            .EnumerateArray().Select(x => x.GetString()!)];

        Assert.Equal(["note"], Required("Order"));
        Assert.Equal(["count"], Required("Line"));
    }
}
