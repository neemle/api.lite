using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-27: the rule that says what an action requires is one rule, read by REST and by MCP alike.
[Trait("Layer", "Unit")]
public sealed class ActionSecurityTests
{
    private sealed record Shape(int Index, bool ClassAuthorize, bool MethodAuthorize, bool Permission, bool CurrentUser)
    {
        public bool Expected => ClassAuthorize || MethodAuthorize || Permission || CurrentUser;
    }

    private static readonly Shape[] Shapes =
    [
        .. Enumerable.Range(0, 16).Select(i => new Shape(i, (i & 1) != 0, (i & 2) != 0, (i & 4) != 0, (i & 8) != 0)),
    ];

    private static string Member(Shape s, string attributes, string verb) =>
        $$"""
            {{(s.MethodAuthorize ? "[Authorize]" : "")}}
            {{(s.Permission ? "[RequirePermission(\"p\")]" : "")}}
            {{attributes}}
            {{verb}}
            public Task<Outcome<Thing>> A({{(s.CurrentUser ? "[CurrentUser] Guid userId" : "")}}) => Act.Run();
        """;

    private static string RestSource() => """
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        [assembly: System.Reflection.AssemblyMetadata("Neemle.ApiLite.ModelFreePermissions.v1", "p")]
        namespace Agree;
        public sealed record Thing(Guid Id);
        public static class Act
        {
            public static Task<Outcome<Thing>> Run() => Task.FromResult(Outcome<Thing>.Ok(new Thing(Guid.Empty)));
        }
        """ + string.Concat(Shapes.Select(s => $$"""

        [ApiController("c{{s.Index}}")]
        {{(s.ClassAuthorize ? "[Authorize]" : "")}}
        public class C{{s.Index}}
        {
        {{Member(s, "", "[Get(\"x\")]")}}
        }
        """));

    private static string ToolAttributes(int index) =>
        "[McpAccess(McpAccessClass.Unscoped, Reason = \"f\")]"
        + $"[McpTool(\"c{index}.a\", Description = \"d\", Mask = \"m\", "
        + "View = typeof(ThingView), Serialized = typeof(SecJson))]";

    private static string McpSource() => McpSecurityHarness.DeclaredVariant(string.Concat(Shapes.Select(s => $$"""

        {{(s.ClassAuthorize ? "[Authorize]" : "")}}
        public class C{{s.Index}}
        {
        {{Member(s, ToolAttributes(s.Index), "")}}
        }
        """)));

    [Fact(DisplayName = "[SEC][APIL-27] for every combination of class and method [Authorize], "
        + "[RequirePermission] and [CurrentUser] the shared rule, the REST endpoint and the MCP wrapper agree")]
    public void The_rule_and_both_surfaces_agree()
    {
        var rest = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("Agree" + Guid.NewGuid().ToString("N"),
                [GeneratorCompileHarness.Parse(RestSource())], GeneratorCompileHarness.PlatformReferences(),
                nullable: false),
            new ApiGenerator());
        Assert.DoesNotContain(rest.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        var endpoints = rest.Text("ApiLite.Endpoints.g.cs");
        var mcp = McpSecurityHarness.Compile(McpSource());
        Assert.DoesNotContain(mcp.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);

        foreach (var shape in Shapes)
        {
            var symbol = rest.Output.GetTypeByMetadataName($"Agree.C{shape.Index}")!
                .GetMembers("A").OfType<IMethodSymbol>().Single();
            Assert.Equal(shape.Expected, ActionSecurity.Of(symbol).Authorize);
            Assert.Equal(shape.Permission, ActionSecurity.Of(symbol).Permission is not null);

            var start = endpoints.IndexOf($"/c{shape.Index}/x", StringComparison.Ordinal);
            var end = endpoints.IndexOf("MapGet", start, StringComparison.Ordinal);
            var route = endpoints[start..(end < 0 ? endpoints.Length : end)];
            Assert.Equal(shape.Expected, route.Contains("IAuthenticator", StringComparison.Ordinal));
            Assert.Equal(shape.Permission, route.Contains("HasPermissionAsync", StringComparison.Ordinal));

            var wrapper = McpSecurityHarness.Wrapper(mcp.Tools, $"C{shape.Index}ATool");
            Assert.Equal(shape.Expected, wrapper.Contains("\"Unauthorized\"", StringComparison.Ordinal));
            Assert.Equal(shape.Permission, wrapper.Contains("HasPermissionAsync", StringComparison.Ordinal));
        }
    }

    [Fact(DisplayName = "[SEC][APIL-27] [CurrentPat] does not require authentication: the predicate is the "
        + "one REST has always applied")]
    public void A_pat_parameter_does_not_make_an_action_private()
    {
        var compilation = GeneratorCompileHarness.Compile(
            "Pat" + Guid.NewGuid().ToString("N"),
            """
            using System;
            using Neemle.ApiLite;
            public class P { public void A([CurrentPat] string pat) { } }
            """,
            GeneratorCompileHarness.PlatformReferences(), nullable: false);
        var method = compilation.GetTypeByMetadataName("P")!.GetMembers("A").OfType<IMethodSymbol>().Single();

        Assert.False(ActionSecurity.Of(method).Authorize);
    }

    [Fact(DisplayName = "[SEC][APIL-27][R2-F04] the default tenant and scope question is asked of an authenticated "
        + "action unless its controller skips the resource gates, as REST does; a null permission is still a gate")]
    public void The_default_question_follows_the_controller_and_the_authentication()
    {
        var compilation = GeneratorCompileHarness.Compile(
            "Skip" + Guid.NewGuid().ToString("N"),
            """
            using System;
            using Neemle.ApiLite;
            [ApiController("a", SkipResourceGates = true)]
            public class Skipping { [Authorize] public void A() { } }
            [ApiController("b")]
            public class Resolving
            {
                [Authorize] public void A() { }
                public void Open() { }
                [RequirePermission(null!)] public void NoKey() { }
            }
            """,
            GeneratorCompileHarness.PlatformReferences(), nullable: false);
        ActionSecurity.Security Of(string type, string method) => ActionSecurity.Of(
            compilation.GetTypeByMetadataName(type)!.GetMembers(method).OfType<IMethodSymbol>().Single());

        Assert.False(McpToolGenerator.RoleGates.Of(Of("Skipping", "A")).Default);
        Assert.True(McpToolGenerator.RoleGates.Of(Of("Resolving", "A")).Default);
        Assert.False(McpToolGenerator.RoleGates.Of(Of("Resolving", "Open")).Default);
        Assert.True(Of("Resolving", "NoKey").Authorize);
        Assert.Equal("", Of("Resolving", "NoKey").Permission);
    }
}
