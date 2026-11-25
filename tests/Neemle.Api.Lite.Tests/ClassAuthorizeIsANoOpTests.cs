using System;
using System.Linq;
using Neemle.Api.Lite.Generator;
using Microsoft.AspNetCore.Http;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Neemle.Api.Lite.Tests;

public sealed class ClassAuthorizeIsANoOpTests
{
    private const string Without = """
        using Microsoft.AspNetCore.Http;
        using Neemle.Api.Lite;

        namespace FxProbe;

        [ApiController("projects/{projectId}/probe")]
        public class ProbeController
        {
            [Get("")]
            public System.Threading.Tasks.Task<IResult> Get([CurrentUser] System.Guid userId, System.Guid projectId) =>
                System.Threading.Tasks.Task.FromResult(Results.Ok());
        }
        """;

    private const string With = """
        using Microsoft.AspNetCore.Http;
        using Neemle.Api.Lite;

        namespace FxProbe;

        [ApiController("projects/{projectId}/probe")]
        [Authorize]
        public class ProbeController
        {
            [Get("")]
            public System.Threading.Tasks.Task<IResult> Get([CurrentUser] System.Guid userId, System.Guid projectId) =>
                System.Threading.Tasks.Task.FromResult(Results.Ok());
        }
        """;

    [Fact(DisplayName = "AC14 a class-level [Authorize] leaves ApiLite.Endpoints.g.cs byte-identical")]
    public void The_endpoint_generator_output_is_unchanged_by_the_class_attribute()
    {
        var without = Generate(new ApiGenerator(), "ApiLite.Endpoints.g.cs", Without);
        var with = Generate(new ApiGenerator(), "ApiLite.Endpoints.g.cs", With);

        Assert.False(string.IsNullOrWhiteSpace(without), "the generator produced no endpoint source for the probe controller");
        Assert.Contains("CanAccessProject", without, StringComparison.Ordinal);
        Assert.Contains("CanAccessProject", with, StringComparison.Ordinal);

        Assert.Equal(without, with);
    }

    [Fact(DisplayName = "AC14 a class-level [Authorize] leaves ApiLite.OpenApi.g.cs byte-identical")]
    public void The_openapi_generator_output_is_unchanged_by_the_class_attribute()
    {
        var without = Generate(new OpenApiGenerator(), "ApiLite.OpenApi.g.cs", Without);
        var with = Generate(new OpenApiGenerator(), "ApiLite.OpenApi.g.cs", With);

        Assert.False(string.IsNullOrWhiteSpace(without), "the generator produced no OpenAPI source for the probe controller");
        Assert.Equal(without, with);
    }


    public static TheoryData<string, string, string, bool> ActionShapes() => new()
    {
        {
            "List: {workspaceId} token",
            """[Get("workspaces/{workspaceId}/projects")]""",
            "List([CurrentUser] System.Guid userId, System.Guid workspaceId)",
            true
        },
        {
            "Update: {id} token, which the generator does not match",
            """[Put("projects/{id}")]""",
            "Update([CurrentUser] System.Guid userId, System.Guid id)",
            false
        },
        {
            "ReadBySlugs: slug-only route, no tenant token",
            """[Get("workspaces/by-slug/{wsSlug}/projects/by-slug/{projSlug}")]""",
            "ReadBySlugs([CurrentUser] System.Guid userId, string wsSlug, string projSlug)",
            false
        },
        {
            "Create: [RequirePermission] makes authorize true independently of the parameter",
            """
            [Post("workspaces/{workspaceId}/projects")]
                [RequirePermission("project.create")]
            """,
            "Create([CurrentUser] System.Guid userId, System.Guid workspaceId)",
            true
        },
        {
            "Search: an optional scalar query parameter",
            """[Get("workspaces/{workspaceId}/projects/search")]""",
            "Search([CurrentUser] System.Guid userId, System.Guid workspaceId, string? q, int? limit)",
            true
        },
        {
            "Filter: a multi-value query parameter, no tenant token",
            """[Get("projects/filter")]""",
            "Filter([CurrentUser] System.Guid userId, System.Collections.Generic.IReadOnlyList<string> tag)",
            false
        },
        {
            "Fetch: a REQUIRED (non-nullable) query parameter, which emits a 400 guard",
            """[Get("projects/fetch")]""",
            "Fetch([CurrentUser] System.Guid userId, System.Guid tenant)",
            false
        },
        {
            "Described: a documented query parameter, which emits a description but no check",
            """[Get("projects/described")]""",
            """Described([CurrentUser] System.Guid userId, [ApiParam("which projects to return")] string? kind)""",
            false
        },
        {
            "Constrained: an enumerated multi-value parameter, which emits both a check and an enum",
            """[Get("projects/constrained")]""",
            """Constrained([CurrentUser] System.Guid userId, [ApiParam("phases", Values = new[] { "open", "closed" })] System.Collections.Generic.IReadOnlyList<string> phase)""",
            false
        },
        {
            "Bounded: a documented route token beside a bounded numeric query parameter",
            """[Get("projects/{slug}/bounded")]""",
            """Bounded([CurrentUser] System.Guid userId, [ApiParam("the project slug", MinLength = 2)] string slug, [ApiParam("page size", Minimum = 1, Maximum = 200)] int? limit)""",
            false
        },
        {
            "Restricted: a single-valued multi parameter, which emits an arity guard and a non-array schema",
            """[Get("projects/restricted")]""",
            """Restricted([CurrentUser] System.Guid userId, [ApiParam("which phase", Single = true)] System.Collections.Generic.IReadOnlyList<string> phase)""",
            false
        },
        {
            "Both: a single-valued multi parameter that ALSO constrains its one occurrence",
            """[Get("projects/both")]""",
            """Both([CurrentUser] System.Guid userId, [ApiParam("which phase", Single = true, Values = new[] { "open", "closed" })] System.Collections.Generic.IReadOnlyList<string> phase)""",
            false
        },
    };

    [Theory]
    [MemberData(nameof(ActionShapes))]
    public void The_class_attribute_is_a_no_op_on_every_action_shape_this_controller_declares(
        string label, string actionAttributes, string signature, bool expectHook)
    {
        var without = Probe(actionAttributes, signature, authorize: false);
        var with = Probe(actionAttributes, signature, authorize: true);

        foreach (var (generator, fileName) in new (IIncrementalGenerator, string)[]
                 {
                     (new ApiGenerator(), "ApiLite.Endpoints.g.cs"),
                     (new OpenApiGenerator(), "ApiLite.OpenApi.g.cs"),
                 })
        {
            var a = Generate(generator, fileName, without);
            var b = Generate(generator, fileName, with);

            Assert.False(string.IsNullOrWhiteSpace(a), $"{label}: the generator produced no {fileName}");
            Assert.Equal(a, b);
        }

        var endpoints = Generate(new ApiGenerator(), "ApiLite.Endpoints.g.cs", with);
        Assert.Contains("Authenticate", endpoints, StringComparison.Ordinal);
        var hooked = endpoints.Contains("CanAccessTenant", StringComparison.Ordinal)
                  || endpoints.Contains("CanAccessProject", StringComparison.Ordinal);
        Assert.Equal(expectHook, hooked);
    }

    private static string Probe(string actionAttributes, string signature, bool authorize) => $$"""
        using Microsoft.AspNetCore.Http;
        using Neemle.Api.Lite;

        namespace FxProbe;

        [ApiController(Versioned = true)]
        {{(authorize ? "[Authorize]" : "")}}
        public class ProbeController
        {
            {{actionAttributes}}
            public System.Threading.Tasks.Task<IResult> {{signature}} =>
                System.Threading.Tasks.Task.FromResult(Results.Ok());
        }
        """;

    private static string Generate(IIncrementalGenerator generator, string fileName, string source)
    {
        var compilation = CSharpCompilation.Create(
            "FxAuthorizeProbe",
            [CSharpSyntaxTree.ParseText(source)],
            References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        CSharpGeneratorDriver.Create(generator)
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);

        var errors = diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
        Assert.Empty(errors);

        return string.Concat(output.SyntaxTrees
            .Where(t => t.FilePath.EndsWith(fileName, StringComparison.Ordinal))
            .Select(t => t.ToString()));
    }

    private static readonly MetadataReference[] References = BuildReferences();

    private static MetadataReference[] BuildReferences()
    {
        Type[] required =
        [
            typeof(object),
            typeof(Neemle.Api.Lite.ApiControllerAttribute),
            typeof(Neemle.Api.Lite.AuthorizeAttribute),
            typeof(IResult),
            typeof(Results),
        ];
        _ = required.Length;

        return AppDomain.CurrentDomain.GetAssemblies()
            .Where(a => !a.IsDynamic && !string.IsNullOrEmpty(a.Location))
            .Select(a => (MetadataReference)TestMetadataCache.FromFile(a.Location))
            .ToArray();
    }
}
