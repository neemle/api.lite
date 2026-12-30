using System;
using System.Linq;
using Neemle.ApiLite.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Neemle.ApiLite.Tests;

public class ApiGeneratorLeadingSlashRouteTests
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

        [Neemle.ApiLite.ApiController("things")]
        class OptedInController
        {
            public OptedInController() {}

            [Neemle.ApiLite.Get("/foo")]
            public void ActionWithLeadingSlash() {}

            [Neemle.ApiLite.Get("foo")]
            public void ActionWithRelativeRoute() {}
        }

        [Neemle.ApiLite.ApiController]
        class OptedOutController
        {
            public OptedOutController() {}

            [Neemle.ApiLite.Get("/foo")]
            public void ActionWithLeadingSlash() {}
        }
        """;

    private static ApiGenerator.Controller ReadFakeController(string name)
    {
        var tree = CSharpSyntaxTree.ParseText(Source);
        var compilation = GeneratorCompileHarness.Compiles(
            CSharpCompilation.Create("LeadingSlashTest", [tree], References,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)));
        var model = compilation.GetSemanticModel(tree);
        var classDecl = tree.GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(c => c.Identifier.Text == name);
        var symbol = (INamedTypeSymbol)model.GetDeclaredSymbol(classDecl)!;
        return ApiGenerator.ReadController(symbol);
    }

    [Fact]
    public void Opted_in_action_with_leading_slash_route_sets_HasLeadingSlash_true()
    {
        var controller = ReadFakeController("OptedInController");
        var action = controller.Actions.Single(a => a.Name == "ActionWithLeadingSlash");

        Assert.True(action.HasLeadingSlash);
        Assert.Equal("/foo", action.RawRoute);

        Assert.Equal("/api/v1/things/foo", action.Route);
        Assert.NotEqual(action.Route, action.RawRoute);
        Assert.StartsWith("/", action.RawRoute);
    }

    [Fact]
    public void Opted_in_action_with_relative_route_sets_HasLeadingSlash_false()
    {
        var controller = ReadFakeController("OptedInController");
        var action = controller.Actions.Single(a => a.Name == "ActionWithRelativeRoute");

        Assert.False(action.HasLeadingSlash);
        Assert.Equal("foo", action.RawRoute);
    }

    [Fact]
    public void Plain_non_opted_in_action_with_leading_slash_route_sets_HasLeadingSlash_false()
    {
        var controller = ReadFakeController("OptedOutController");
        var action = controller.Actions.Single(a => a.Name == "ActionWithLeadingSlash");

        Assert.False(action.HasLeadingSlash);
        Assert.Equal("/foo", action.RawRoute);
    }
}
