using System.Text.RegularExpressions;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ModelDeclarationDocsPinsTests
{
    private static string Flat(string page) =>
        GeneratorCompileHarness.Flat(File.ReadAllText(LibraryTree.Path(page.Split('/'))));

    public static TheoryData<string, string> StatedReadme => new()
    {
        { "README.md",
            "needs no access declaration, and the demo writes none" },
        { "README.md",
            "internal facade over the providers configured with `options.Auth`" },
        { "README.md",
            "except `ApiLiteResolvableKinds`" },
        { "README.md",
            "its own result type" },
        { "README.md",
            "except `ApiLiteResolvableKinds` (a class of yours that a tool with a `Resolved` access "
            + "needs)" },
    };

    public static TheoryData<string, string> StatedInstallation => new()
    {
        { "docs/installation-manual.md",
            "The library ships no `IAuthorizer` and no service of a declaration" },
        { "docs/installation-manual.md",
            "except `ApiLiteResolvableKinds`, which a tool with a `Resolved` access needs" },
        { "docs/installation-manual.md",
            "declared with assembly attributes, not with properties" },
    };

    public static TheoryData<string, string> StatedConcepts1 => new()
    {
        { "docs/concepts.md",
            "a host that declares none needs none (an `Unscoped` one is accepted and ignored, and a "
            + "`Bound` or `Resolved` one names a model nobody declares: `APILITE026`)" },
        { "docs/concepts.md",
            "A tool that names no model asks `IAuthorizer` once, and so does a tool whose model "
            + "arguments are all optional `Bound` ones and all absent; a root with no `Permission` "
            + "method is asked of `IAuthorizer`" },
        { "docs/concepts.md",
            "the `Permission` method of the root of the chain of the model its route names" },
        { "docs/concepts.md",
            "`IAuthorizer` for a permission check no root `Permission` method answers, or for a "
            + "tool that names no model or whose model ids are all `Bound` with an `AbsentReason`" },
        { "docs/concepts.md",
            "an absent optional `Bound` argument" },
        { "docs/concepts.md",
            "In a host that configures no surface with `options.Auth`, the registered "
            + "`IAuthenticator` is asked for every MCP call (`401` without a caller)" },
        { "docs/concepts.md",
            "once a surface is configured, its providers decide (`401` for a challenge, a failure "
            + "or no outcome)" },
        { "docs/concepts.md",
            "turns the model gates off for its REST routes, and on MCP removes the default question "
            + "of its tools" },
    };

    public static TheoryData<string, string> StatedConcepts2 => new()
    {
        { "docs/concepts.md",
            "so a host must register the service of any model whose method the tool calls" },
        { "docs/concepts.md",
            "refuses the call before any model is asked (a `Resolved` access has already called "
            + "`Resolve`)" },
        { "docs/concepts.md",
            "A private tool needs an `IAuthenticator` or a provider configured for the MCP surface" },
        { "docs/concepts.md",
            "the providers give a challenge, a failure or no outcome" },
        { "docs/concepts.md",
            "no route or tool of it is gated by a model" },
        { "docs/concepts.md",
            "needs only the services of the models it resolves, of its gates, of the parents it "
            + "asks for" },
        { "docs/concepts.md",
            "at least one `[McpTool]`, and the default `ApiLiteMcpToolSpec`" },
        { "docs/concepts.md",
            "and a host that registered none is served an anonymous caller" },
    };

    public static TheoryData<string, string> StatedConcepts3 => new()
    {
        { "docs/concepts.md",
            "a public tool is not open to such a request" },
        { "docs/concepts.md",
            "a caller the providers passed as anonymous reaches the public tools only" },
    };

    public static TheoryData<string, string> StatedConfiguration1 => new()
    {
        { "docs/configuration-manual.md",
            "A host that declares no model needs none (an `Unscoped` one is accepted and ignored, "
            + "and a `Bound` or `Resolved` one names a model nobody declares: `APILITE026`)" },
        { "docs/configuration-manual.md",
            "no MCP tool needs an access declaration" },
        { "docs/configuration-manual.md",
            "In a host that configures no surface with `options.Auth`, the registered "
            + "`IAuthenticator` is asked for every call" },
        { "docs/configuration-manual.md",
            "the registered `IAuthenticator` is then reached only through "
            + "`UseRegisteredAuthenticator()`" },
        { "docs/configuration-manual.md",
            "The host class needs nothing else for access" },
        { "docs/configuration-manual.md",
            "except `ApiLiteResolvableKinds`" },
        { "docs/configuration-manual.md",
            "are refused on its REST actions" },
        { "docs/configuration-manual.md",
            "with none registered the caller is anonymous (the dispatcher receives an empty `Guid`) "
            + "and the call is answered" },
    };

    public static TheoryData<string, string> StatedConfiguration2 => new()
    {
        { "docs/configuration-manual.md",
            "an authenticated outcome is the caller" },
        { "docs/configuration-manual.md",
            "the surface it is served on has no provider, and either the host registered none or it "
            + "registered one and some surface is configured" },
    };

    public static TheoryData<string, string> StatedDiagnostics => new()
    {
        { "docs/diagnostics.md",
            "needs no `[McpAccess]` on a tool (an `Unscoped` one is accepted and ignored, and a "
            + "`Bound` or `Resolved` one names a model nobody declares: `APILITE026`)" },
        { "docs/diagnostics.md",
            "for a method served only as a tool, which this project declares, it names none, "
            + "whatever else the assembly serves" },
        { "docs/diagnostics.md",
            "record, virtual or not" },
        { "docs/diagnostics.md",
            "A missing audit declaration is reported when an action or tool of this project needs "
            + "it" },
        { "docs/diagnostics.md",
            "served as a REST action (alone or also as a tool), which this project cannot change" },
    };

    public static TheoryData<string, string> StatedMigration => new()
    {
        { "docs/migration-model-declaration.md",
            "needs no access declaration on any tool (an `Unscoped` one is accepted and ignored, "
            + "and a `Bound` or `Resolved` one names a model nobody declares: `APILITE026`)" },
        { "docs/migration-model-declaration.md",
            "which answers with the ids the facts hold" },
        { "docs/migration-model-declaration.md",
            "while an abstract class, and a class read through a deriving class that declares an "
            + "action, are not reported" },
        { "docs/migration-model-declaration.md",
            "on a REST action the first always won, on a tool both together were already an error" },
        { "docs/migration-model-declaration.md",
            "the constructors of the type that contains it with their parameters" },
        { "docs/migration-model-declaration.md",
            "A class, record or struct that implements `IAuthorizer`" },
        { "docs/migration-model-declaration.md",
            "a record or class that is not abstract and that none of its own calls binds or reads" },
        { "docs/migration-model-declaration.md",
            "the attributes, constructors, properties and accessors of a bound body type" },
    };

    public static TheoryData<string, string> StatedDevelopment => new()
    {
        { "docs/dynamic-fields.md",
            "the first block of \"A complete example\"" },
        { "docs/development-manual.md",
            "that starts with `src/`, `tests/`, `docs/`, `demo/`, `scripts/` or `docker/`" },
        { "docs/development-manual.md",
            "no error and no `APILITE` diagnostic" },
    };

    public static TheoryData<string, string> WithdrawnReadme => new()
    {
        { "README.md",
            "writes no access declaration at all" },
        { "README.md",
            "its own access service" },
    };

    public static TheoryData<string, string> WithdrawnConfiguration => new()
    {
        { "docs/configuration-manual.md",
            "authenticates nobody" },
        { "docs/configuration-manual.md",
            "with none registered there is no caller, and every call is answered `401`" },
    };

    public static TheoryData<string, string> WithdrawnConcepts => new()
    {
        { "docs/concepts.md",
            "every MCP call is authenticated with it" },
        { "docs/concepts.md",
            "refuses the call unasked" },
        { "docs/concepts.md",
            "a host must register the service of the model for it" },
    };

    public static TheoryData<string, string> WithdrawnMigration => new()
    {
        { "docs/migration-model-declaration.md",
            "the first always won; remove one" },
        { "docs/migration-model-declaration.md",
            "a deriving class that declares none, or a static handler class, is `APILITE063`" },
    };

    public static TheoryData<string, string> WithdrawnDevelopment => new()
    {
        { "docs/development-manual.md",
            "build and generate with no diagnostic" },
        { "docs/development-manual.md",
            "every repository path a page names in code font exists" },
    };

    public static TheoryData<string, string> WithdrawnInstallation => new()
    {
        { "docs/installation-manual.md",
            "the route tokens" },
    };

    [Theory(DisplayName = "[APIL-186] a page states what the code does, in the words that were checked against it")]
    [MemberData(nameof(StatedReadme))]
    [MemberData(nameof(StatedInstallation))]
    [MemberData(nameof(StatedConcepts1))]
    [MemberData(nameof(StatedConcepts2))]
    [MemberData(nameof(StatedConcepts3))]
    [MemberData(nameof(StatedConfiguration1))]
    [MemberData(nameof(StatedConfiguration2))]
    [MemberData(nameof(StatedDiagnostics))]
    [MemberData(nameof(StatedMigration))]
    [MemberData(nameof(StatedDevelopment))]
    public void The_page_states(string page, string sentence) =>
        Assert.Contains(sentence, Flat(page), StringComparison.Ordinal);

    [Theory(DisplayName = "[APIL-186] a page no longer says what the code does not do")]
    [MemberData(nameof(WithdrawnReadme))]
    [MemberData(nameof(WithdrawnConfiguration))]
    [MemberData(nameof(WithdrawnConcepts))]
    [MemberData(nameof(WithdrawnMigration))]
    [MemberData(nameof(WithdrawnDevelopment))]
    [MemberData(nameof(WithdrawnInstallation))]
    public void The_page_no_longer_says(string page, string sentence) =>
        Assert.DoesNotContain(sentence, Flat(page), StringComparison.Ordinal);
}
