using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ModelEndpointGoldenTests
{
    private const string Members = """
        [Authorize] [RequirePermission("p.read")] [AuditPermissionDenial("e", "a")] [Get("t/{tenantId}")]
        public Task<IResult> T(Guid tenantId) => null!;
        [Authorize] [LvKeyed("billing")] [Get("k/{tenantId}")] public Task<IResult> K(Guid tenantId) => null!;
        [Authorize] [RequirePermission("p.read")] [Get("s/{scopeId}")] public Task<IResult> S(Guid scopeId) => null!;
        [Authorize] [Get("plain")] public Task<IResult> P() => null!;
        """;

    private static readonly Lazy<string> Declared = new(() =>
        ModelRestRun.Endpoints(Members, ModelRestHosts.LeaseVibe, ModelRestHosts.LeaseVibeTypes));

    private static readonly Lazy<string> OverTenantAccess = new(() =>
        ModelRestRun.Endpoints(
            Members.Replace("[AuditPermissionDenial(\"e\", \"a\")]", "").Replace("[LvKeyed(\"billing\")]", "[RequireTenantMember]"),
            TenantDeclarations.Access, ""));

    private static string Whole(string endpoints, string route)
    {
        var quote = endpoints.IndexOf("\"" + route + "\"", StringComparison.Ordinal);
        Assert.True(quote >= 0, "no emitted action for route " + route);
        var start = endpoints.LastIndexOf("app.Map", quote, StringComparison.Ordinal);
        var end = endpoints.IndexOf("\n        });", start, StringComparison.Ordinal);
        return Lines(endpoints[start..end] + "\n});");
    }

    private static string Lines(string text) =>
        string.Join("\n", text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0));

    private const string Authenticate = """
        var __uid = ctx.RequestServices.GetRequiredService<global::Neemle.ApiLite.IAuthenticator>().Authenticate(ctx);
        if (__uid is null)
        {
        await global::Neemle.ApiLite.ApiHelpers.Unauthorized().ExecuteAsync(ctx);
        return;
        }
        """;

    private const string GuidUser =
        "if (!global::System.Guid.TryParse(__uid, out var __cu_guid))\n{\n"
        + "await Results.Text(\"{\\\"error\\\":\\\"" + CurrentUserRefusal.Text + "\\\"}\", "
        + "\"application/json\", null, 400).ExecuteAsync(ctx);\nreturn;\n}";

    private static string ReadId(string token) =>
        "if (global::Neemle.ApiLite.ApiParamChecks.IsPadded(ctx.Request.RouteValues[\"" + token
        + "\"]?.ToString() ?? \"\"))\n{\nawait Results.Text(\"{\\\"error\\\":\\\"route parameter '" + token
        + "' must be a valid guid\\\"}\", \"application/json\", null, 400).ExecuteAsync(ctx);\nreturn;\n}\n"
        + "var __rv_" + token + " = global::System.Guid.TryParse(ctx.Request.RouteValues[\"" + token
        + "\"]?.ToString() ?? \"\", out var __rt_" + token + ") ? __rt_" + token + " : (global::System.Guid?)null;\n"
        + "if (__rv_" + token + " is null)\n{\nawait Results.Text(\"{\\\"error\\\":\\\"route parameter '" + token
        + "' must be a valid guid\\\"}\", \"application/json\", null, 400).ExecuteAsync(ctx);\nreturn;\n}\n"
        + "var __" + token + " = __rv_" + token + ".Value;\n";

    private const string Forbid = """
        {
        await global::Neemle.ApiLite.ApiHelpers.Forbidden().ExecuteAsync(ctx);
        return;
        }
        """;

    private const string Admission = """
        if (!await ctx.RequestServices.GetRequiredService<global::Neemle.ApiLite.IAdmissionStage>().AdmitAsync(ctx))
        {
        if (global::Neemle.ApiLite.AdmissionRefusal.Unanswered(ctx))
        {
        await global::Neemle.ApiLite.ApiHelpers.Forbidden().ExecuteAsync(ctx);
        }
        return;
        }
        """;

    [Fact(DisplayName = "golden: the endpoint of a LeaseVibe-shaped declaration with a permission and a denial audit")]
    public void Tenant_route_golden()
    {
        Assert.Equal(
            Lines("""
            app.MapGet("t/{tenantId}", async (HttpContext ctx) =>
            {
            """ + "\n" + Authenticate + "\n" + GuidUser + "\n" + ReadId("tenantId") + """
            var __tenantIdAccess = ctx.RequestServices.GetRequiredService<global::LvAccess>();
            if (!await __tenantIdAccess.CanAccessTenant(__cu_guid, __tenantId))
            """ + "\n" + Forbid + """

            global::LvFacts.Of(ctx).TenantId = __tenantId;
            """ + "\n" + Admission + """

            if (!await ctx.RequestServices.GetRequiredService<global::LvAccess>().TenantPermission(__cu_guid, __tenantId, "p.read"))
            {
            await ctx.RequestServices.GetRequiredService<global::LvAudit>().Record(__cu_guid, "e", global::System.Guid.Empty, "a", __tenantId);
            await global::Neemle.ApiLite.ApiHelpers.Forbidden().ExecuteAsync(ctx);
            return;
            }
            var __c = new global::C();
            var tenantId = global::LvFacts.Of(ctx).TenantId!.Value;
            {
            var __r = await __c.T(tenantId);
            await __r.ExecuteAsync(ctx);
            }
            });
            """),
            Whole(Declared.Value, "t/{tenantId}"));
    }

    [Fact(DisplayName = "golden: the endpoint of a child model with a permission asked of its root")]
    public void Scope_route_golden()
    {
        Assert.Equal(
            Lines("""
            app.MapGet("s/{scopeId}", async (HttpContext ctx) =>
            {
            """ + "\n" + Authenticate + "\n" + GuidUser + "\n" + ReadId("scopeId") + """
            var __scopeIdAccess = ctx.RequestServices.GetRequiredService<global::LvAccess>();
            if (!await __scopeIdAccess.CanAccessScope(__cu_guid, __scopeId))
            """ + "\n" + Forbid + """

            global::LvFacts.Of(ctx).ScopeId = __scopeId;
            var __scopeIdParent = await __scopeIdAccess.ScopeTenantId(__scopeId);
            if (__scopeIdParent is null)
            """ + "\n" + Forbid + """

            global::LvFacts.Of(ctx).TenantId = __scopeIdParent!.Value;
            """ + "\n" + Admission + """

            if (!await ctx.RequestServices.GetRequiredService<global::LvAccess>().TenantPermission(__cu_guid, __scopeIdParent!.Value, "p.read"))
            """ + "\n" + Forbid + """

            var __c = new global::C();
            var scopeId = global::LvFacts.Of(ctx).ScopeId!.Value;
            {
            var __r = await __c.S(scopeId);
            await __r.ExecuteAsync(ctx);
            }
            });
            """),
            Whole(Declared.Value, "s/{scopeId}"));
    }

    [Fact(DisplayName = "golden: an action that names no model is the same endpoint with and without a declaration")]
    public void A_plain_route_is_byte_equal_with_and_without_declarations()
    {
        var undeclared = ModelRestRun.Endpoints(
            "[Authorize] [Get(\"plain\")] public Task<IResult> P() => null!;", "", "");

        Assert.Equal(Whole(undeclared, "plain"), Whole(Declared.Value, "plain"));
    }

    [Theory(DisplayName = "parity: the 401 block, the 403 block, the admission block and the order of the steps are "
                          + "those a declaration over the runtime tenant access gets; only the calls to host members "
                          + "differ")]
    [InlineData("t/{tenantId}")]
    [InlineData("s/{scopeId}")]
    public void The_pipeline_is_the_same_over_every_declaration(string route)
    {
        var declared = Whole(Declared.Value, route);
        var other = Whole(OverTenantAccess.Value, route);

        foreach (var part in new[] { Lines(Authenticate), Lines(Forbid), Lines(Admission) })
        {
            Assert.Contains(part, declared);
            Assert.Contains(part, other);
        }

        int[] Order(string text) =>
        [
            text.IndexOf("Unauthorized()", StringComparison.Ordinal), text.IndexOf("Forbidden()", StringComparison.Ordinal),
            text.IndexOf("IAdmissionStage", StringComparison.Ordinal),
            text.IndexOf("HasPermission", StringComparison.Ordinal) is var asked and >= 0
                ? asked : text.IndexOf("TenantPermission", StringComparison.Ordinal),
            text.IndexOf("var __c = new", StringComparison.Ordinal),
        ];
        Assert.Equal(Order(other).Select(i => i >= 0).ToArray(), Order(declared).Select(i => i >= 0).ToArray());
        Assert.True(Order(declared).SequenceEqual(Order(declared).Order()));
        Assert.True(Order(other).SequenceEqual(Order(other).Order()));
    }
}
