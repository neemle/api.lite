using System.Reflection;
using System.Text.Json;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.EndpointRuntimeHarness;

namespace Neemle.ApiLite.Tests;

// Rulebook 701.4, information integrity of what is served anonymously: the OpenAPI document must declare the bearer
// requirement on exactly the operations the generated endpoint authenticates (method or class [Authorize],
// [RequirePermission], a [CurrentUser] parameter) and on no public one, so the published contract matches the gate.
[Trait("Layer", "Integration")]
public sealed class SecOpenApiSecurityDeclarationTests
{
    private const string Source = """
        using System;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;

        [assembly: System.Reflection.AssemblyMetadata("Neemle.ApiLite.TenantFreePermissions.v1", "things.write")]

        namespace SecDoc;

        [ApiController("things")]
        public class ThingsController
        {
            [Get("method")] [Authorize]
            public Task<IResult> ByMethod() => Task.FromResult(Results.Ok());

            [Get("permission")] [RequirePermission("things.write")]
            public Task<IResult> ByPermission() => Task.FromResult(Results.Ok());

            [Get("user")]
            public Task<IResult> ByUser([CurrentUser] Guid userId) => Task.FromResult(Results.Ok());

            [Get("open")]
            public Task<IResult> Open() => Task.FromResult(Results.Ok());
        }

        [ApiController("secure")] [Authorize]
        public class SecureController
        {
            [Get("a")]
            public Task<IResult> A() => Task.FromResult(Results.Ok());
        }
        """;

    private static readonly Lazy<JsonDocument> Served = new(() =>
    {
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("SecDoc", Source, GeneratorCompileHarness.PlatformReferences()),
            new ApiGenerator(), new OpenApiGenerator());
        AssertNoErrors("generator", run.Diagnostics);
        return JsonDocument.Parse(SecOpenApi.Document(GeneratorCompileHarness.EmitAndLoad(run)));
    });

    [Theory(DisplayName = "[SEC][UC-007] an operation the endpoint authenticates (method or class [Authorize], "
                          + "[RequirePermission], [CurrentUser]) declares the bearer security requirement")]
    [InlineData("/api/v1/things/method")]
    [InlineData("/api/v1/things/permission")]
    [InlineData("/api/v1/things/user")]
    [InlineData("/api/v1/secure/a")]
    public void A_protected_operation_declares_the_bearer_requirement(string path)
    {
        var operation = Served.Value.RootElement.GetProperty("paths").GetProperty(path).GetProperty("get");

        Assert.Equal("""[{"bearer":[]}]""", operation.GetProperty("security").GetRawText());
    }

    [Fact(DisplayName = "[SEC][UC-007] a public operation declares no security requirement, so the document does not "
                        + "claim a protection the endpoint does not enforce")]
    public void A_public_operation_declares_no_requirement()
    {
        var paths = Served.Value.RootElement.GetProperty("paths");
        var operation = paths.GetProperty("/api/v1/things/open").GetProperty("get");

        Assert.False(operation.TryGetProperty("security", out _));
    }
}
