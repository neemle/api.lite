using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class EventDeclarationGateTests
{
    private const string Tool = "[McpTool(\"t.run\", Description = \"d\")] public Task Run() => Task.CompletedTask;";

    private static string[] Unasked(string declarations) =>
    [
        .. EventDeclarationFixture.Run(declarations).Diagnostics
            .Where(d => d.Id == "APILITE063").Select(d => d.GetMessage()),
    ];

    [Theory(DisplayName = "[SEC][UC-045] [APIL-114 AC4] the access of an event type is asked, so it is not reported")]
    [InlineData("[McpEvent(\"a\")] [Authorize] public sealed record E(string Id);")]
    [InlineData("[McpEvent(\"a\")] [RequirePermission(\"p\")] public sealed record E(string Id);")]
    [InlineData("[McpEvent(\"a\")] [Authorize] [RequirePermission(\"p\")] public sealed class E;")]
    [InlineData("[McpEvent(\"a\")] [RequirePermission(\"p\")] public abstract record E(string Id);")]
    public void An_event_type_is_not_reported(string declarations) => Assert.Empty(Unasked(declarations));

    [Theory(DisplayName = "[SEC][UC-045] [APIL-114 AC4] every other access attribute on a type is still reported")]
    [InlineData("[RequirePermission(\"p\")] public sealed record E(string Id);", "RequirePermission")]
    [InlineData("[Authorize] public sealed record E(string Id);", "Authorize")]
    [InlineData("[McpEvent(\"a\")] [RequirePermission(\"p\")] public class E { " + Tool + " }", "RequirePermission")]
    [InlineData("[McpEvent(\"a\")] [RequirePermission(\"p\")] public class E { } public class S : E { " + Tool + " }",
        "RequirePermission")]
    [InlineData("public class B { " + Tool + " } [McpEvent(\"a\")] [RequirePermission(\"p\")] public class E : B { }",
        "RequirePermission")]
    [InlineData("public class B { " + Tool + " } [McpEvent(\"a\")] [Authorize] public class E : B { }", "Authorize")]
    [InlineData("[McpEvent(\"a\")] public class E { [RequirePermission(\"p\")] public void Run() { } }",
        "RequirePermission")]
    [InlineData("[McpEvent(\"a\")] [Authorize] [ApiController(\"x\")] public sealed record E(string Id) "
        + "{ [Get(\"\")] public string Read() => Id; }", "Authorize")]
    [InlineData("[McpEvent(\"a\")] [RequirePermission(\"p\")] [ApiController(\"x\")] public sealed record E(string Id) "
        + "{ [Get(\"\")] public string Read() => Id; }", "RequirePermission")]
    [InlineData("[McpEvent(\"a\")] [RequirePermission(\"p\")] public class E "
        + "{ [Get(\"\")] public string Read() => \"\"; }", "RequirePermission")]
    public void Everything_else_is_reported(string declarations, string gate) =>
        Assert.Contains("[" + gate + "]", Assert.Single(Unasked(declarations)), StringComparison.Ordinal);

    [Fact(DisplayName = "[SEC][UC-045] [APIL-114 AC4] a declared gate attribute on an event type is still reported, "
                        + "for a model gate is asked of a call only")]
    public void A_gate_on_an_event_type_is_reported()
    {
        var source = McpSecurityHarness.DeclaredHead
            + "\n[McpEvent(\"a\")] [Authorize] [SecOwner] public sealed record E(string Id);\n}";
        var references = GeneratorCompileHarness.PlatformReferencesWith(
            new[] { "Neemle.ApiLite.Runtime.dll", "Neemle.ApiLite.UnitTests.dll" }
                .Select(f => Path.Combine(AppContext.BaseDirectory, f)));

        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("EventGate", source, references), new RegistrationGenerator());

        var reported = Assert.Single(run.Diagnostics, d => d.Id == "APILITE063");
        Assert.Contains("SecOwner", reported.GetMessage(), StringComparison.Ordinal);
    }
}
