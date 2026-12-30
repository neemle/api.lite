using System;
using System.Linq;
using Neemle.ApiLite.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Neemle.ApiLite.Tests;

public class ApiGeneratorTokenDetectionTests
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
            public class ApiControllerAttribute : System.Attribute { public ApiControllerAttribute(string prefix = "") {} }
            public class GetAttribute : System.Attribute { public GetAttribute(string route) {} }
        }

        [Neemle.ApiLite.ApiController]
        class FakeController
        {
            public FakeController() {}

            [Neemle.ApiLite.Get("/tenants/{tenantId}/things")]
            public void ActionWithTenantIdToken() {}

            [Neemle.ApiLite.Get("/scopes/{scopeId}/things")]
            public void ActionWithScopeIdToken() {}

            [Neemle.ApiLite.Get("/plain")]
            public void ActionWithNeitherToken() {}
        }
        """;

    private static ApiGenerator.Controller ReadFakeController()
    {
        var tree = CSharpSyntaxTree.ParseText(Source);
        var compilation = GeneratorCompileHarness.Compiles(
            CSharpCompilation.Create("TokenDetectionTest", [tree], References,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)));
        var model = compilation.GetSemanticModel(tree);
        var classDecl = tree.GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.Text == "FakeController");
        var symbol = (INamedTypeSymbol)model.GetDeclaredSymbol(classDecl)!;
        return ApiGenerator.ReadController(symbol, TwoModels);
    }

    private static readonly ModelDeclarations TwoModels = ModelDeclarations.Empty with
    {
        Models = [Model("tenantId"), Model("scopeId")],
    };

    private static ModelDeclaration Model(string token) =>
        new(token, "global::System.Guid", "global::S", null, new ModelMethods(null, null, null, null));

    [Fact]
    public void Route_carrying_the_tenantId_token_sets_HasTenantToken_only()
    {
        var controller = ReadFakeController();
        var action = controller.Actions.Single(a => a.Name == "ActionWithTenantIdToken");

        Assert.Equal(["tenantId"], action.RouteTokens);
    }

    [Fact]
    public void Route_carrying_the_scopeId_token_sets_HasScopeToken_only()
    {
        var controller = ReadFakeController();
        var action = controller.Actions.Single(a => a.Name == "ActionWithScopeIdToken");

        Assert.Equal(["scopeId"], action.RouteTokens);
    }

    [Fact]
    public void Route_carrying_neither_token_sets_neither_flag()
    {
        var controller = ReadFakeController();
        var action = controller.Actions.Single(a => a.Name == "ActionWithNeitherToken");

        Assert.Empty(action.RouteTokens);
    }

    [Fact]
    public void All_three_actions_are_discovered_with_their_routes_intact()
    {
        var controller = ReadFakeController();
        Assert.Equal(3, controller.Actions.Length);
        Assert.Contains(controller.Actions, a => a.Route == "/tenants/{tenantId}/things");
        Assert.Contains(controller.Actions, a => a.Route == "/scopes/{scopeId}/things");
        Assert.Contains(controller.Actions, a => a.Route == "/plain");
    }
}
