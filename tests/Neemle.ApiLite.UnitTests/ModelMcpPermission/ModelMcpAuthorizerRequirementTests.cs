using Microsoft.CodeAnalysis;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class ModelMcpAuthorizerRequirementTests
{
    private const string Answered = "Permission = nameof(MmAccess.Permission)";

    private const string Types = """
        public sealed class MmAccess
        {
            public Task<bool> Permission(Guid caller, Guid id, string permission) =>
                Task.FromResult(true);
        }
        """;

    private const string Required =
        """[McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]""";

    private const string Optional =
        """[McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId", AbsentReason = "all")]""";

    private const string Unnamed = """[McpAccess(McpAccessClass.Unscoped, Reason = "user level")]""";

    private static ModelMcpRun.Built Build(string access, string parameters, string permission, bool loaded)
    {
        var declarations = $$"""
            [assembly: ApiLiteModel("tenantId", typeof(Guid), typeof(MmAccess){{permission}})]
            """;
        var tools = $$"""
            [Authorize]
            public class Tools
            {
                [RequirePermission("items.write")]
                {{access}}
                [McpTool("check", Description = "d", Mask = "Masked", {{ModelMcpRun.Tool}})]
                public Task<Outcome<Thing>> Check({{parameters}}) => Act.Run();
            }
            """;
        return ModelMcpRun.Compile(ModelMcpRun.Source(tools, declarations, Types), loaded);
    }

    private static bool Requires(ModelMcpRun.Built built) =>
        built.RegistrationText.Contains("IAuthorizer", StringComparison.Ordinal);

    [Fact(DisplayName = "a required root that declares Permission needs no plain authorizer at start-up")]
    public void A_required_root_permission_requires_no_plain_authorizer()
    {
        var built = Build(Required, "Guid tenantId", ", " + Answered, loaded: false);

        Assert.DoesNotContain(built.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.False(Requires(built));
    }

    [Fact(DisplayName = "a required root that declares no Permission, an optional id and a tool naming no model need "
        + "the plain authorizer at start-up")]
    public void A_plain_question_requires_the_authorizer()
    {
        Assert.True(Requires(Build(Required, "Guid tenantId", "", loaded: false)));
        Assert.True(Requires(Build(Optional, "Guid? tenantId", ", " + Answered, loaded: false)));
        Assert.True(Requires(Build(Unnamed, "", ", " + Answered, loaded: false)));
    }

    [Fact(DisplayName = "a required root permission answers with no plain authorizer registered")]
    public void A_required_root_answers_without_the_authorizer()
    {
        var session = new ModelMcpRun.Session(Build(Required, "Guid tenantId", ", " + Answered, loaded: true));

        var answer = session.Call("check", """{"tenantId":"aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"}""");

        Assert.False(answer.IsError, answer.Wire);
        Assert.Equal(1, session.Ran);
    }

    [Fact(DisplayName = "a present optional id asks its root permission and resolves no plain authorizer")]
    public void A_present_optional_id_resolves_no_authorizer()
    {
        var session = new ModelMcpRun.Session(Build(Optional, "Guid? tenantId", ", " + Answered, loaded: true));

        var answer = session.Call("check", """{"tenantId":"aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"}""");

        Assert.False(answer.IsError, answer.Wire);
        Assert.Equal(1, session.Ran);
    }
}
