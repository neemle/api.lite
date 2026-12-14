using System.Text.RegularExpressions;
using Neemle.ApiLite.Generator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public class ActorScopeEmissionTests
{
    private const string Helper = "global::Fixture.Actor.EnterUser";

    private const string Bound = "[McpAccess(McpAccessClass.Bound, Model = \"scopeId\", Arg = \"scopeId\")]";

    private const string ActorSource = """

        namespace Fixture
        {
            public static class Actor
            {
                public static System.IDisposable EnterUser(System.Guid userId) => new Scope();

                private sealed class Scope : System.IDisposable
                {
                    public void Dispose() { }
                }
            }

            public sealed class UniqueViolation : System.Exception { }
        }
        """;

    private const string RestSource = """
        using System;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;

        namespace ActorHarness
        {
            [ApiController("things")]
            public class HarnessController
            {
                [Get("current")]
                public Task<IResult> ByCurrentUser([CurrentUser] Guid userId) =>
                    Task.FromResult(Results.Text("current", "text/plain"));

                [Get("authorized")]
                [Authorize]
                public Task<IResult> ByAuthorize() =>
                    Task.FromResult(Results.Text("authorized", "text/plain"));

                [Post("open")]
                public Task<IResult> Anonymous() =>
                    Task.FromResult(Results.Text("open", "text/plain"));
            }
        }
        """ + ActorSource;

    private static readonly Lazy<SyntaxTree> RestTree = new(EmitRest);

    private static SyntaxTree EmitRest()
    {
        Type[] touched =
        [
            typeof(IAuthenticator),
            typeof(ApiControllerAttribute),
            typeof(ITenantAccess),
            typeof(ApiHelpers),
            typeof(RequestFacts),
            typeof(IResult),
            typeof(EndpointRouteBuilderExtensions),
            typeof(ServiceProviderServiceExtensions),
        ];
        Assert.All(touched, t => Assert.NotNull(t.Assembly.Location));

        var compilation = GeneratorCompileHarness.Compile(
            "ActorRest", RestSource, GeneratorCompileHarness.LoadedAssemblyReferences(), nullable: false);
        var outcome = GeneratorCompileHarness.Run(compilation, BuildProperties.WithActorAndUniqueCatch, new ApiGenerator());

        Assert.DoesNotContain(outcome.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        var tree = Assert.Single(outcome.Output.SyntaxTrees,
            t => t.FilePath.EndsWith("ApiLite.Endpoints.g.cs", StringComparison.Ordinal));

        var unresolved = outcome.Output.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error
                && d.Location.SourceTree == tree
                && Regex.IsMatch(d.GetMessage(), "Actor|__actor"))
            .Select(d => d.ToString());
        Assert.Empty(unresolved);
        return tree;
    }

    private static string McpGenerated()
    {
        var source = McpTemplate
            .Replace("{SCOPE}", Bound, StringComparison.Ordinal)
            .Replace("{PARAMS}", "Guid id, string scopeId", StringComparison.Ordinal) + ActorSource;
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("ActorScope", source, GeneratorCompileHarness.FrameworkReferences(systemTextJson: false)),
            BuildProperties.WithActorAndUniqueCatch,
            new McpToolGenerator());
        Assert.DoesNotContain(run.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        var generated = run.Text("ApiLite.McpTools.g.cs");
        Assert.False(string.IsNullOrWhiteSpace(generated));
        return generated;
    }

    private static IReadOnlyDictionary<string, BlockSyntax> EmittedActions(SyntaxTree tree) =>
        tree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(i => i.Expression is MemberAccessExpressionSyntax m
                && m.Name.Identifier.Text.StartsWith("Map", StringComparison.Ordinal)
                && i.ArgumentList.Arguments.Count == 2
                && i.ArgumentList.Arguments[1].Expression is ParenthesizedLambdaExpressionSyntax { Block: not null })
            .ToDictionary(
                i => ((LiteralExpressionSyntax)i.ArgumentList.Arguments[0].Expression).Token.ValueText,
                i => ((ParenthesizedLambdaExpressionSyntax)i.ArgumentList.Arguments[1].Expression).Block!,
                StringComparer.Ordinal);

    private static IEnumerable<InvocationExpressionSyntax> HelperCalls(SyntaxNode scope) =>
        scope.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(i => i.Expression.ToString() == Helper);

    private static bool IsActorScope(StatementSyntax statement) =>
        statement is LocalDeclarationStatementSyntax { UsingKeyword.RawKind: not 0 } local
        && local.Declaration.Variables.Count == 1
        && local.Declaration.Variables[0].Initializer?.Value is InvocationExpressionSyntax call
        && call.Expression.ToString() == Helper;

    private static int IndexOfStatement(BlockSyntax body, Func<StatementSyntax, bool> match)
    {
        var statements = body.Statements.ToList();
        return statements.FindIndex(s => match(s));
    }

    [Fact(DisplayName = "the REST template emits the actor scope exactly once in each authenticated action, as a using at the top of the action body, and none in an anonymous one")]
    public void The_rest_template_scopes_the_actor_per_authenticated_action()
    {
        var actions = EmittedActions(RestTree.Value);
        Assert.Equal(3, actions.Count);

        foreach (var (route, body) in actions)
        {
            var calls = HelperCalls(body).ToList();
            if (route.EndsWith("/open", StringComparison.Ordinal))
            {
                Assert.Empty(calls);
                continue;
            }

            Assert.Single(calls);
            Assert.Single(body.Statements, IsActorScope);
            Assert.Equal("global::System.Guid.Parse(__uid)", calls[0].ArgumentList.Arguments.Single().ToString());
        }
    }

    [Fact(DisplayName = "the REST actor scope sits after the 401 return and before the hooks, the admission stage, the permission gate and the action call")]
    public void The_rest_actor_scope_precedes_every_later_step()
    {
        var actions = EmittedActions(RestTree.Value);

        foreach (var body in actions.Where(a => !a.Key.EndsWith("/open", StringComparison.Ordinal)).Select(a => a.Value))
        {
            var scope = IndexOfStatement(body, IsActorScope);
            var unauthorized = IndexOfStatement(body, s => s.ToString().Contains("Unauthorized()", StringComparison.Ordinal));
            var stage = IndexOfStatement(body, s => s.ToString().Contains("AdmitAsync", StringComparison.Ordinal));
            var action = IndexOfStatement(body, s => s.ToString().Contains("new global::ActorHarness.HarnessController", StringComparison.Ordinal));

            Assert.True(unauthorized >= 0 && stage >= 0 && action >= 0, "the emitted action no longer carries the 401, the stage or the action call");
            Assert.True(unauthorized < scope, "the actor is entered before the caller is known to be authenticated");
            Assert.True(scope < stage, "the actor scope does not cover the admission stage");
            Assert.True(stage < action, "the admission stage does not precede the action");
            Assert.True(scope < action, "the actor scope does not cover the action call");
        }
    }

    [Fact(DisplayName = "the MCP template emits the actor scope exactly once per tool, as the first statement of the tool method and before every binding and the action call")]
    public void The_mcp_template_scopes_the_actor_before_the_bindings()
    {
        var tree = CSharpSyntaxTree.ParseText(McpGenerated());

        var method = Assert.Single(
            tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>(),
            m => m.ParameterList.Parameters.Any(p => p.Identifier.Text == "__uid") && m.Body is not null
                && HelperCalls(m.Body).Any());

        var calls = HelperCalls(method.Body!).ToList();
        Assert.Single(calls);
        Assert.Equal("__uid", calls[0].ArgumentList.Arguments.Single().ToString());
        // A private tool refuses an anonymous caller (APIL-27) before the actor is scoped to it: the scope is the first
        // statement, or the one right after that refusal.
        var refused = method.Body!.Statements[0].ToString().Contains("\"Unauthorized\"", StringComparison.Ordinal);
        var first = refused ? 1 : 0;
        Assert.True(IsActorScope(method.Body.Statements[first]));

        var action = IndexOfStatement(method.Body, s => s.ToString().Contains("new global::ActorScope.ThingController", StringComparison.Ordinal));
        Assert.True(action > 1, "the tool method no longer carries a binding before the action call");
        Assert.Equal(1, method.Body.Statements.Count(IsActorScope));
    }

    [Fact(DisplayName = "exactly one helper sets the user actor: neither template emits any actor member but EnterUser, and neither emits a system scope")]
    public void Only_the_one_helper_is_emitted()
    {
        var mcp = McpGenerated();
        var rest = RestTree.Value.ToString();

        foreach (var text in new[] { mcp, rest })
        {
            var members = Regex.Matches(text, @"Fixture\.Actor\w*\.(\w+)").Select(m => m.Groups[1].Value).Distinct().ToList();
            Assert.Equal(["EnterUser"], members);
            Assert.DoesNotContain("EnterSystem", text, StringComparison.Ordinal);
        }
    }

    [Fact(DisplayName = "without an actor binding the REST template emits no actor scope")]
    public void No_actor_binding_emits_no_actor_scope()
    {
        var compilation = GeneratorCompileHarness.Compile(
            "ActorRestOff", RestSource, GeneratorCompileHarness.LoadedAssemblyReferences(), nullable: false);
        var outcome = GeneratorCompileHarness.Run(compilation, new ApiGenerator());

        Assert.DoesNotContain(outcome.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.DoesNotContain("Fixture.Actor", outcome.Text("ApiLite.Endpoints.g.cs"), StringComparison.Ordinal);
    }

    private const string McpTemplate = """
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;

        [assembly: Neemle.ApiLite.Declarations.ApiLiteModel("scopeId", typeof(System.Guid), typeof(ActorScope.ScopeAccess),
            Reach = nameof(ActorScope.ScopeAccess.Reach))]

        namespace Neemle.ApiLite.Declarations
        {
            [AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
            public sealed class ApiLiteModelAttribute(string token, Type id, Type service) : Attribute
            {
                public string Token { get; } = token;
                public Type Id { get; } = id;
                public Type Service { get; } = service;
                public string? Reach { get; set; }
                public string? Parent { get; set; }
                public string? ParentOf { get; set; }
                public string? Permission { get; set; }
                public string? Resolve { get; set; }
            }
        }

        namespace Neemle.ApiLite
        {
            [AttributeUsage(AttributeTargets.Class)]
            public sealed class McpToolHostAttribute : Attribute { }

            public enum McpAccessClass { Bound, Resolved, Unscoped }

            [AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
            public sealed class McpAccessAttribute(McpAccessClass access) : Attribute
            {
                public McpAccessClass Access { get; } = access;
                public string Model { get; set; } = "";
                public string Arg { get; set; } = "";
                public string Kind { get; set; } = "";
                public string IdArg { get; set; } = "";
                public string Reason { get; set; } = "";
                public string AbsentReason { get; set; } = "";
            }

            [AttributeUsage(AttributeTargets.Method)]
            public sealed class McpToolAttribute : Attribute
            {
                public McpToolAttribute(string tool) { Tool = tool; }
                public string Tool { get; }
                public string Description { get; set; } = "";
                public string Mask { get; set; } = "";
                public Type? View { get; set; }
                public Type? Serialized { get; set; }
                public string Render { get; set; } = "Render";
                public string Structured { get; set; } = "";
                public string StampFrom { get; set; } = "";
                public string Audit { get; set; } = "";
                public string[] Arguments { get; set; } = new string[0];
            }

            [AttributeUsage(AttributeTargets.Parameter)]
            public sealed class CurrentUserAttribute : Attribute { }

            [AttributeUsage(AttributeTargets.Parameter)]
            public sealed class CurrentPatAttribute : Attribute { }
        }

        namespace System.Text.Json.Serialization
        {
            [AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
            public sealed class JsonSerializableAttribute : Attribute
            {
                public JsonSerializableAttribute(Type type) { Registered = type; }
                public Type Registered { get; }
            }
        }

        namespace Neemle.ApiLite
        {
            public static class ResolvableKinds
            {
                public const string Parcel = "parcel";
                public const string Page = "page";
                public static readonly string NotAConstant = "batch";
            }
        }

        namespace Neemle.ApiLite
        {
            public sealed class Outcome<T> { }

            public enum OutcomeErrorKind { Validation, Forbidden, NotFound, Conflict }

            public static class McpWire
            {
                public static string ToolError(string id, string message, string? structured = null) => "";
                public static string ToolText(string id, string message, string? structured = null) => "";
                public static string BuildToolErrorEnvelope(OutcomeErrorKind kind, string message) => "";
            }

            public readonly record struct McpToolArgumentSpec(
                string Name, string Type, bool Required, string? Hint, bool AcceptsBareString = false,
                System.Collections.Generic.IReadOnlyList<string>? SatisfiedBy = null);

            public readonly record struct McpToolSpec(
                string Name, string Description, System.Collections.Generic.IReadOnlyList<McpToolArgumentSpec> Args);

            public static class McpArgs
            {
                public static System.Guid? GidN(object a, string name) => null;
                public static string? Str(object a, string name) => null;
            }
        }

        namespace ActorScope
        {
            public sealed record ThingBody(string? Name, string? ScopeId);

            public sealed class Thing
            {
                public Guid Id { get; set; }
            }

            public static class ThingView
            {
                public static string Render(Thing thing) => "";
            }

            [System.Text.Json.Serialization.JsonSerializable(typeof(Thing))]
            public sealed class ThingJson { }

            public sealed class ScopeAccess
            {
                public Task<bool> Reach(Guid caller, Guid id) => Task.FromResult(true);
            }

            public sealed class ThingController
            {
                {SCOPE}
                [McpTool("thing.update",
                    Description = "update one thing",
                    Mask = "Thing not found or access denied",
                    View = typeof(ThingView),
                    Serialized = typeof(ThingJson))]
                public Task<Neemle.ApiLite.Outcome<Thing>> Update([CurrentUser] Guid userId, {PARAMS}) =>
                    Task.FromResult(new Neemle.ApiLite.Outcome<Thing>());
            }

            [McpToolHost]
            public partial class FixtureHost
            {
                public FixtureHost() { }

                public Task Audit(
                    object token, Guid tenantId, Guid scopeId, string entityType, Guid entityId, string action) =>
                    Task.CompletedTask;
                public void Stamp(Guid tenantId, Guid scopeId) { }

                private sealed record Arg(string Name, string Type, bool Required, string? Hint = null, bool AcceptsBareString = false);
                private static Arg Req(string n, string? hint = null) => new(n, "string", true, hint);

                private static readonly (string Name, string Desc, Arg[] Args)[] Tools =
                {
                    ("other.tool", "a tool this fixture does not generate", [Req("id")]),
                };
            }
        }
        """;
}
