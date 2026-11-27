using System;
using System.Linq;
using Neemle.ApiLite.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Neemle.ApiLite.Tests;

public class ApiGeneratorSkipTenantResolutionTests
{
    private static readonly MetadataReference[] References =
        AppDomain.CurrentDomain.GetAssemblies()
            .Where(a => !a.IsDynamic && !string.IsNullOrEmpty(a.Location))
            .Where(a => a.GetType("Neemle.ApiLite.IAuthenticator") is null)
            .Select(a => (MetadataReference)TestMetadataCache.FromFile(a.Location))
            .ToArray();

    private const string Source = """
        namespace Neemle.ApiLite
        {
            public class ApiControllerAttribute : System.Attribute
            {
                public ApiControllerAttribute(string prefix = "") {}
                public bool Versioned { get; set; }
                public bool SkipTenantResolution { get; set; }
            }
            public class GetAttribute : System.Attribute { public GetAttribute(string route) {} }
            public class PostAttribute : System.Attribute { public PostAttribute(string route) {} }
        }

        [Neemle.ApiLite.ApiController("admin/companies", SkipTenantResolution = true)]
        class FakeSuperAdminController
        {
            public FakeSuperAdminController() {}

            [Neemle.ApiLite.Post("{tenantId}/plan")]
            public void SetPlan() {}
        }

        [Neemle.ApiLite.ApiController]
        class FakeOrdinaryController
        {
            public FakeOrdinaryController() {}

            [Neemle.ApiLite.Get("/tenants/{tenantId}/things")]
            public void ActionWithTenantIdToken() {}
        }
        """;

    private static ApiGenerator.Controller ReadFakeController(string name)
    {
        var tree = CSharpSyntaxTree.ParseText(Source);
        var compilation = CSharpCompilation.Create("SecurityFixTest", [tree], References);
        var model = compilation.GetSemanticModel(tree);
        var classDecl = tree.GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.Text == name);
        var symbol = (INamedTypeSymbol)model.GetDeclaredSymbol(classDecl)!;
        return ApiGenerator.ReadController(symbol);
    }

    [Fact]
    public void SkipTenantResolution_true_suppresses_HasTenantToken_even_though_the_route_carries_the_token()
    {
        var controller = ReadFakeController("FakeSuperAdminController");
        var action = controller.Actions.Single(a => a.Name == "SetPlan").Resolve(ApiLiteBindings.Default);

        Assert.Contains("{tenantId}", action.Route);
        Assert.False(action.HasTenantToken);
        Assert.False(action.HasScopeToken);
    }

    [Fact]
    public void SkipTenantResolution_absent_leaves_ordinary_token_detection_unchanged()
    {
        var controller = ReadFakeController("FakeOrdinaryController");
        var action = controller.Actions.Single(a => a.Name == "ActionWithTenantIdToken").Resolve(ApiLiteBindings.Default);

        Assert.True(action.HasTenantToken);
    }

    [Fact]
    public void HasSkipTenantResolution_reads_the_named_argument_directly()
    {
        var tree = CSharpSyntaxTree.ParseText(Source);
        var compilation = CSharpCompilation.Create("SecurityFixTest2", [tree], References);
        var model = compilation.GetSemanticModel(tree);

        var superAdminDecl = tree.GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.Text == "FakeSuperAdminController");
        var superAdminSymbol = (INamedTypeSymbol)model.GetDeclaredSymbol(superAdminDecl)!;
        Assert.True(ApiGenerator.HasSkipTenantResolution(superAdminSymbol));

        var ordinaryDecl = tree.GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.Text == "FakeOrdinaryController");
        var ordinarySymbol = (INamedTypeSymbol)model.GetDeclaredSymbol(ordinaryDecl)!;
        Assert.False(ApiGenerator.HasSkipTenantResolution(ordinarySymbol));
    }
}
