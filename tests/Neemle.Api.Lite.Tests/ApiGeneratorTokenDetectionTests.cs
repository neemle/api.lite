using System;
using System.Linq;
using Neemle.Api.Lite.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Neemle.Api.Lite.Tests;

public class ApiGeneratorTokenDetectionTests
{
    private static readonly MetadataReference[] References =
        AppDomain.CurrentDomain.GetAssemblies()
            .Where(a => !a.IsDynamic && !string.IsNullOrEmpty(a.Location))
            .Where(a => a.GetType("Neemle.Api.Lite.IAuthenticator") is null)
            .Select(a => (MetadataReference)TestMetadataCache.FromFile(a.Location))
            .ToArray();

    private const string Source = """
        namespace Neemle.Api.Lite
        {
            public class ApiControllerAttribute : System.Attribute { public ApiControllerAttribute(string prefix = "") {} }
            public class GetAttribute : System.Attribute { public GetAttribute(string route) {} }
        }

        [Neemle.Api.Lite.ApiController]
        class FakeController
        {
            public FakeController() {}

            [Neemle.Api.Lite.Get("/workspaces/{workspaceId}/things")]
            public void ActionWithWorkspaceIdToken() {}

            [Neemle.Api.Lite.Get("/projects/{projectId}/things")]
            public void ActionWithProjectIdToken() {}

            [Neemle.Api.Lite.Get("/plain")]
            public void ActionWithNeitherToken() {}
        }
        """;

    private static ApiGenerator.Controller ReadFakeController()
    {
        var tree = CSharpSyntaxTree.ParseText(Source);
        var compilation = CSharpCompilation.Create("TokenDetectionTest", [tree], References);
        var model = compilation.GetSemanticModel(tree);
        var classDecl = tree.GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.Text == "FakeController");
        var symbol = (INamedTypeSymbol)model.GetDeclaredSymbol(classDecl)!;
        return ApiGenerator.ReadController(symbol);
    }

    [Fact]
    public void Route_carrying_the_workspaceId_token_sets_HasWorkspaceIdToken_only()
    {
        var controller = ReadFakeController();
        var action = controller.Actions.Single(a => a.Name == "ActionWithWorkspaceIdToken");

        Assert.True(action.HasWorkspaceIdToken);
        Assert.False(action.HasProjectIdToken);
    }

    [Fact]
    public void Route_carrying_the_projectId_token_sets_HasProjectIdToken_only()
    {
        var controller = ReadFakeController();
        var action = controller.Actions.Single(a => a.Name == "ActionWithProjectIdToken");

        Assert.False(action.HasWorkspaceIdToken);
        Assert.True(action.HasProjectIdToken);
    }

    [Fact]
    public void Route_carrying_neither_token_sets_neither_flag()
    {
        var controller = ReadFakeController();
        var action = controller.Actions.Single(a => a.Name == "ActionWithNeitherToken");

        Assert.False(action.HasWorkspaceIdToken);
        Assert.False(action.HasProjectIdToken);
    }

    [Fact]
    public void All_three_actions_are_discovered_with_their_routes_intact()
    {
        var controller = ReadFakeController();
        Assert.Equal(3, controller.Actions.Length);
        Assert.Contains(controller.Actions, a => a.Route == "/workspaces/{workspaceId}/things");
        Assert.Contains(controller.Actions, a => a.Route == "/projects/{projectId}/things");
        Assert.Contains(controller.Actions, a => a.Route == "/plain");
    }
}
