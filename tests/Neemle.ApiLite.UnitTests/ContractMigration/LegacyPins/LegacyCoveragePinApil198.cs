// TRANSITIONAL: APIL-199 deletes this directory
//
// APIL-198 (TL ruling 5e6955ee, RULE LegacyCoveragePin): copies of retired rows that keep Legacy-only src lines at
// 100% until APIL-199 deletes them. The CI gaps log of the tip named these lines; each Pin_ row closes the ones listed.
// 17 of the 18 Pin_ rows are copied verbatim from origin/main 0fa6cf0 (the ten classes of APIL-198, and, after the
// merge of APIL-194/195 retired the Legacy rows that closed them, McpTenancyClassificationTests and
// McpDiagnosticMessageTextTests), apart from the DisplayName prefix, trimmed InlineData rows and line wrapping.
// Pin_legacy_attribute_members is DERIVED, not copied: it
// is built from the old The_method_attributes lines for the two Legacy types (allowed by TL ruling 5e6955ee).
// Not part of the 126-row balance.
//
// src file:line / branch                                   -> Pin_ row
//   McpToolGenerator.cs 2529-2533 (TenantFree stands alone)  -> Pin_tenant_free_stands_alone
//   McpToolGenerator.cs 2552-2560 (ReadScope shape switch)   -> Pin_wrong_members, Pin_absent_reason_on_tenant_free,
//                                                              Pin_bound_naming_neither, Pin_members_the_class_does_not_take
//   McpToolGenerator.cs 1332-1336 (ScopeArgUndeclared)       -> Pin_argument_that_is_not_declared
//   McpToolGenerator.cs 1319, 1354-1361 (Resolved IdArg)     -> Pin_resolved_id_argument_not_declared, Pin_resolved_tool_is_emitted
//   McpToolGenerator.Security.cs 151-152, 184, 331-338       -> Pin_skip_controller_text, Pin_denial_without_a_tenant, Pin_text_tenant_denial, Pin_stamp_text_of_the_Legacy_standard_tools, Pin_role_gate_on_a_loose_id_argument
//   McpToolGenerator.cs 2562 (ReadScope shape switch default arm)  -> Pin_unknown_class_value
//   McpToolGenerator.cs 2570-2573 (TenantFree without a Reason)  -> Pin_tenant_free_with_no_reason
//   McpToolGenerator.cs 2576-2579 (Resolved kind not covered)    -> Pin_resolved_kind_outside_the_covered_set
//   McpToolGenerator.Security.cs 329 (GuidArgReason, no argument) -> Pin_APILITE035_names_the_tool_then_the_reason
//   Runtime McpTenancyAttribute, RequireTenantOwnerOrPermissionAttribute -> Pin_legacy_attribute_members
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.McpSecurityHarness;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class LegacyCoveragePinApil198Tests
{
    private const string TenantFree = "[McpTenancy(McpTenancyClass.TenantFree, Reason = \"user-level tool\")]";

    private const string BoundOnScope = "[McpTenancy(McpTenancyClass.Bound, ScopeArg = \"scopeId\")]";

    private const string Resolved =
        "[McpTenancy(McpTenancyClass.Resolved, Kind = ResolvableKinds.Parcel, IdArg = \"id\")]";

    private static Diagnostic Only(Diagnostic[] diagnostics, string id)
    {
        var reported = diagnostics.Where(d => d.Id == id).ToList();
        Assert.True(reported.Count == 1,
            $"expected exactly one {id}, got {reported.Count}: "
            + string.Join(" | ", diagnostics.Select(d => d.Id + ":" + d.GetMessage())));
        Assert.Equal(DiagnosticSeverity.Error, reported[0].Severity);
        return reported[0];
    }

    private static (Diagnostic[] Diagnostics, string Generated) PinRun(string source) =>
        PinGenerated(GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("ScopeFixture", source, PinFrameworkOnly),
            BuildProperties.WithActorAndUniqueCatch,
            new McpToolGenerator()));

    private static (Diagnostic[] Diagnostics, string Generated) PinGenerated(GeneratorCompileHarness.Outcome run) =>
        ([.. run.Diagnostics], run.Text("ApiLite.McpTools.g.cs"));

    private static readonly MetadataReference[] PinFrameworkOnly =
        GeneratorCompileHarness.FrameworkReferences(systemTextJson: false);

    private static string PinFixture(string? scope, string parameters = "Guid id") =>
        PinFixtureTemplate
            .Replace("{SCOPE}", scope ?? "", StringComparison.Ordinal)
            .Replace("{PARAMS}", parameters, StringComparison.Ordinal);


    [Theory(DisplayName = "PIN copy: a declaration carrying members its class does not take, or missing ones it needs, is refused")]
    [InlineData("McpTenancyClass.Resolved, IdArg = \"id\"", "Resolved needs both Kind and IdArg")]
    [InlineData("McpTenancyClass.Resolved, Kind = ResolvableKinds.Parcel", "Resolved needs both Kind and IdArg")]
    [InlineData("McpTenancyClass.Bound, Kind = ResolvableKinds.Parcel", "Bound carries no Kind or IdArg")]
    [InlineData("McpTenancyClass.TenantFree, Reason = \"user-level\", IdArg = \"id\"", "TenantFree carries no Kind or IdArg")]
    [InlineData("McpTenancyClass.Bound, Reason = \"because\"", "Bound carries no Reason")]
    [InlineData("McpTenancyClass.Resolved, Kind = ResolvableKinds.Parcel, IdArg = \"id\", Reason = \"because\"", "Resolved carries no Reason")]
    public void Pin_wrong_members(string arguments, string expected)
    {
        var run = PinRun(PinFixture($"[McpTenancy({arguments})]"));

        var reported = Only(run.Diagnostics, "APILITE026");
        Assert.Contains("thing.update", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains(expected, reported.GetMessage(), StringComparison.Ordinal);
    }

    [Theory(DisplayName = "PIN copy: a declaration with an AbsentReason on TenantFree is refused")]
    [InlineData(
        "McpTenancyClass.TenantFree, Reason = \"user-level\", AbsentReason = \"x\"",
        "TenantFree carries no AbsentReason")]
    public void Pin_absent_reason_on_tenant_free(string arguments, string expected)
    {
        var run = PinRun(PinFixture($"[McpTenancy({arguments})]"));

        var reported = Assert.Single(run.Diagnostics, d => d.Id == "APILITE026");
        Assert.Equal(DiagnosticSeverity.Error, reported.Severity);
        Assert.Contains("thing.update", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains(expected, reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "PIN copy: a Bound declaration naming neither a tenant nor a scope argument is refused")]
    public void Pin_bound_naming_neither()
    {
        var run = PinRun(PinFixture("[McpTenancy(McpTenancyClass.Bound)]", "Guid id, string scopeId"));

        var reported = Only(run.Diagnostics, "APILITE026");
        Assert.Contains("thing.update", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("Bound needs TenantArg or ScopeArg", reported.GetMessage(), StringComparison.Ordinal);
        Assert.DoesNotContain("ThingUpdateTool", run.Generated, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "PIN copy: Resolved and TenantFree declarations carrying a tenant or scope argument are refused")]
    [InlineData("McpTenancyClass.Resolved, Kind = ResolvableKinds.Parcel, IdArg = \"id\", ScopeArg = \"scopeId\"", "Resolved carries no TenantArg or ScopeArg")]
    [InlineData("McpTenancyClass.TenantFree, Reason = \"user-level\", TenantArg = \"ws\"", "TenantFree carries no TenantArg or ScopeArg")]
    public void Pin_members_the_class_does_not_take(string arguments, string expected)
    {
        var run = PinRun(PinFixture($"[McpTenancy({arguments})]", "Guid id, string scopeId, string ws"));

        var reported = Only(run.Diagnostics, "APILITE026");
        Assert.Contains(expected, reported.GetMessage(), StringComparison.Ordinal);
        Assert.DoesNotContain("ThingUpdateTool", run.Generated, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "PIN copy: a TenantArg or ScopeArg that names no declared argument is refused by name, never skipped")]
    [InlineData("McpTenancyClass.Bound, ScopeArg = \"missing\"", "ScopeArg 'missing'")]
    public void Pin_argument_that_is_not_declared(string arguments, string expected)
    {
        var run = PinRun(PinFixture($"[McpTenancy({arguments})]", "Guid id, string ws"));

        var reported = Only(run.Diagnostics, "APILITE027");
        Assert.Contains("thing.update", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains(expected, reported.GetMessage(), StringComparison.Ordinal);
        Assert.DoesNotContain("ThingUpdateTool", run.Generated, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "PIN copy: an TenantFree declaration beside any other scope declaration is refused")]
    public void Pin_tenant_free_stands_alone()
    {
        var run = PinRun(PinFixture(TenantFree + "\n" + BoundOnScope, "Guid id, string scopeId"));

        var reported = Only(run.Diagnostics, "APILITE026");
        Assert.Contains("TenantFree stands alone", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "PIN copy: a Resolved IdArg that names no declared argument is refused, not skipped")]
    public void Pin_resolved_id_argument_not_declared()
    {
        var run = PinRun(PinFixture(
            "[McpTenancy(McpTenancyClass.Resolved, Kind = ResolvableKinds.Parcel, IdArg = \"missing\")]"));

        var reported = Only(run.Diagnostics, "APILITE024");
        Assert.Contains("thing.update", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("'missing'", reported.GetMessage(), StringComparison.Ordinal);
        Assert.DoesNotContain("ThingUpdateTool", run.Generated, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "PIN copy: a correctly classified Resolved tool builds clean and emits the tool")]
    [InlineData(Resolved, "Guid id")]
    public void Pin_resolved_tool_is_emitted(string scope, string parameters)
    {
        var run = PinRun(PinFixture(scope, parameters));

        Assert.DoesNotContain(run.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.Contains("ThingUpdateTool", run.Generated, StringComparison.Ordinal);
    }

    private static Diagnostic PinReported(string tools)
    {
        var built = Compile(Variant(tools));
        return Assert.Single(built.Diagnostics, d => d.Id == "APILITE034");
    }


    [Fact(DisplayName = "PIN copy: [SEC][APIL-27][R3-F13][R4-F01][R4-F09] generated text: a controller that skips tenant "
        + "resolution has no default question in its wrapper (a permission on it is still asked, for the scope's "
        + "tenant), a sibling that does not has it")]
    public void Pin_skip_controller_text()
    {
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("SecSkip" + Guid.NewGuid().ToString("N"), Variant("""
                [Authorize]
                [ApiController("a", SkipTenantResolution = true)]
                public class Skipping
                {
                    [McpTenancy(McpTenancyClass.Bound, TenantArg = "tenantId")]
                    [McpTool("t.skip", Description = "d", Mask = "m",
                        View = typeof(ThingView), Serialized = typeof(SecJson))]
                    public Task<Outcome<Thing>> Skip(Guid tenantId) => Act.Run();
                }

                [Authorize]
                [ApiController("c", SkipTenantResolution = true)]
                public class SkippingScoped
                {
                    [RequirePermission("items.write")]
                    [McpTenancy(McpTenancyClass.Bound, ScopeArg = "scopeId")]
                    [McpTool("t.skipscope", Description = "d", Mask = "m",
                        View = typeof(ThingView), Serialized = typeof(SecJson))]
                    public Task<Outcome<Thing>> SkipScope(Guid scopeId) => Act.Run();
                }

                [Authorize]
                [ApiController("b")]
                public class Resolving
                {
                    [McpTenancy(McpTenancyClass.Bound, TenantArg = "tenantId")]
                    [McpTool("t.res", Description = "d", Mask = "m",
                        View = typeof(ThingView), Serialized = typeof(SecJson))]
                    public Task<Outcome<Thing>> Res(Guid tenantId) => Act.Run();
                }
                """),
                GeneratorCompileHarness.PlatformReferencesWith(
                    new[] { "Neemle.ApiLite.Runtime.dll", "Neemle.ApiLite.UnitTests.dll" }
                        .Select(f => Path.Combine(AppContext.BaseDirectory, f))),
                uniqueName: false),
            new Generator.McpToolGenerator(), new Generator.RegistrationGenerator(), new Generator.ApiGenerator());
        var tools = run.Text("ApiLite.McpTools.g.cs");

        Assert.DoesNotContain("CanAccessTenant", McpSecurityHarness.Wrapper(tools, "TSkipTool"),
            StringComparison.Ordinal);
        Assert.Contains("CanAccessTenant", McpSecurityHarness.Wrapper(tools, "TResTool"),
            StringComparison.Ordinal);

        // R4-F01: skipping removes the access question, not the permission: the scope's tenant is still read and asked.
        var scoped = McpSecurityHarness.Wrapper(tools, "TSkipscopeTool");
        Assert.DoesNotContain("CanAccessScope", scoped, StringComparison.Ordinal);
        Assert.Contains("ScopeTenantId", scoped, StringComparison.Ordinal);
        Assert.Contains("AskAsync", scoped, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "PIN copy: [SEC][APIL-27] a declaration on a tool with no tenant argument is APILITE034, "
        + "naming the tool")]
    public void Pin_denial_without_a_tenant()
    {
        var diagnostic = PinReported("""
            public class T
            {
                [RequirePermission("p")]
                [AuditPermissionDenial("item", "write")]
                [McpTenancy(McpTenancyClass.TenantFree, Reason = "fixture")]
                [McpTool("t.free", Description = "d", Mask = "m",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Free() => Act.Run();
            }
            """);

        Assert.Contains("t.free", diagnostic.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("TenantArg", diagnostic.GetMessage(), StringComparison.Ordinal);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
    }

    [Fact(DisplayName = "PIN copy: [SEC][APIL-27] a tenant argument that is not a Guid cannot carry a denial row: APILITE034")]
    public void Pin_text_tenant_denial()
    {
        var diagnostic = PinReported("""
            public class T
            {
                [RequirePermission("p")]
                [AuditPermissionDenial("item", "write")]
                [McpTenancy(McpTenancyClass.Bound, TenantArg = "tenantId")]
                [McpTool("t.text", Description = "d", Mask = "m",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Text(string tenantId) => Act.Run();
            }
            """);

        Assert.Contains("required Guid", diagnostic.GetMessage(), StringComparison.Ordinal);
    }


    [Fact(DisplayName = "PIN copy: [SEC][APIL-27][N2-1] generated text: the stamp is emitted for a private tool that names a "
        + "tenant or a scope and for no other, and it precedes the stage")]
    public void Pin_stamp_text_of_the_Legacy_standard_tools()
    {
        var tools = Fixture.Tools;
        var tenant = Wrapper(tools, "AccessTenantTool");
        Assert.Contains("RequestFacts", tenant, StringComparison.Ordinal);
        Assert.True(tenant.IndexOf("RequestFacts", StringComparison.Ordinal)
            < tenant.IndexOf("AdmitAsync", StringComparison.Ordinal), tenant);
        Assert.Contains("RequestFacts", Wrapper(tools, "AccessScopeTool"), StringComparison.Ordinal);
        Assert.DoesNotContain("RequestFacts", Wrapper(tools, "AccessPublicTool"), StringComparison.Ordinal);
        Assert.DoesNotContain("RequestFacts", Wrapper(tools, "OpenPingTool"), StringComparison.Ordinal);
        Assert.DoesNotContain("RequestFacts", Wrapper(tools, "ClassATool"), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "PIN copy: [SEC][APIL-27][QA-R1] a role gate on a tenant or scope argument that is a text, or an "
        + "optional Guid, is APILITE035: the gate asks about a required Guid")]
    public void Pin_role_gate_on_a_loose_id_argument()
    {
        var built = Compile(Variant("""
            [Authorize]
            public class T
            {
                [RequireTenantMember]
                [McpTenancy(McpTenancyClass.Bound, TenantArg = "tenantId")]
                [McpTool("t.text", Description = "d", Mask = "m",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Text(string tenantId) => Act.Run();

                [RequireTenantOwner]
                [McpTenancy(McpTenancyClass.Bound, TenantArg = "tenantId", AbsentReason = "fixture")]
                [McpTool("t.optional", Description = "d", Mask = "m",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Optional(Guid? tenantId = null) => Act.Run();

                [RequireScopeMutate]
                [McpTenancy(McpTenancyClass.Bound, ScopeArg = "scopeId")]
                [McpTool("t.scopetext", Description = "d", Mask = "m",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> ScopeText(string scopeId) => Act.Run();

                [RequireScopeMutate]
                [McpTenancy(McpTenancyClass.Bound, ScopeArg = "scopeId", AbsentReason = "fixture")]
                [McpTool("t.scopeoptional", Description = "d", Mask = "m",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> ScopeOptional(Guid? scopeId = null) => Act.Run();
            }
            """));

        var reported = built.Diagnostics.Where(d => d.Id == "APILITE035").Select(d => d.GetMessage()).ToList();
        var errors = built.Diagnostics.Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error);
        Assert.True(reported.Count == 4, string.Join(" | ", errors.Select(d => d.ToString())));
        foreach (var (tool, argument) in new[]
                 { ("t.text", "TenantArg 'tenantId'"), ("t.optional", "TenantArg 'tenantId'"),
                   ("t.scopetext", "ScopeArg 'scopeId'"), ("t.scopeoptional", "ScopeArg 'scopeId'") })
            Assert.Contains(reported, m => m.Contains("\"" + tool + "\"", StringComparison.Ordinal)
                && m.Contains(argument + " must be a required Guid", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "PIN copy: a class outside Bound, Resolved and TenantFree is refused")]
    public void Pin_unknown_class_value()
    {
        var run = PinRun(PinFixture("[McpTenancy((McpTenancyClass)7)]"));

        Assert.Contains("is not Bound, Resolved or TenantFree", Only(run.Diagnostics, "APILITE026").GetMessage(),
            StringComparison.Ordinal);
    }

    [Theory(DisplayName = "PIN copy: an TenantFree with a blank Reason is refused")]
    [InlineData("")]
    [InlineData("   ")]
    public void Pin_tenant_free_with_no_reason(string reason)
    {
        var run = PinRun(PinFixture($"[McpTenancy(McpTenancyClass.TenantFree, Reason = \"{reason}\")]"));

        var reported = Only(run.Diagnostics, "APILITE025");
        Assert.Contains("thing.update", reported.GetMessage(), StringComparison.Ordinal);
        Assert.DoesNotContain("ThingUpdateTool", run.Generated, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "PIN copy: a Resolved kind ScopeOf does not cover is refused, not treated as TenantFree")]
    public void Pin_resolved_kind_outside_the_covered_set()
    {
        var run = PinRun(PinFixture(
            "[McpTenancy(McpTenancyClass.Resolved, Kind = \"note\", IdArg = \"id\")]"));

        var reported = Only(run.Diagnostics, "APILITE023");
        Assert.Contains("thing.update", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("'note'", reported.GetMessage(), StringComparison.Ordinal);
        Assert.DoesNotContain("ThingUpdateTool", run.Generated, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][APIL-27][N2-6] PIN copy: APILITE035 reads: the tool, a colon, then the reason")]
    public void Pin_APILITE035_names_the_tool_then_the_reason()
    {
        var diagnostic = Assert.Single(Compile(Variant("""
            [Authorize]
            public class Gated
            {
                [RequireTenantMember]
                [McpTenancy(McpTenancyClass.TenantFree, Reason = "fixture")]
                [McpTool("t.member", Description = "d", Mask = "m",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Member() => Act.Run();
            }
            """)).Diagnostics, d => d.Id == "APILITE035");

        Assert.Equal(
            "Sec.Gated.Member ([McpTool(\"t.member\")]): a tenant-role gate asks ITenantAccess about a tenant: the "
            + "tool declares no TenantArg, so the gate has no id to ask about",
            diagnostic.GetMessage(System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact(DisplayName = "PIN copy: the row of the Legacy attribute members: McpTenancy and RequireTenantOwnerOrPermission read back")]
    public void Pin_legacy_attribute_members()
    {
        var resolved = new McpTenancyAttribute(McpTenancyClass.Resolved)
        {
            Kind = "k", IdArg = "i", Reason = "r", TenantArg = "t", ScopeArg = "s", AbsentReason = "a",
        };
        Assert.Equal(
            (McpTenancyClass.Resolved, "k", "i", "r", "t", "s", "a"),
            (resolved.Tenancy, resolved.Kind, resolved.IdArg, resolved.Reason, resolved.TenantArg, resolved.ScopeArg,
                resolved.AbsentReason));
        Assert.NotNull(new RequireTenantOwnerOrPermissionAttribute("p.owner"));
    }


    private const string PinFixtureTemplate = """
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;

        namespace Neemle.ApiLite
        {
            [AttributeUsage(AttributeTargets.Class)]
            public sealed class McpToolHostAttribute : Attribute { }

            public enum McpTenancyClass { Bound, Resolved, TenantFree }

            [AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
            public sealed class McpTenancyAttribute(McpTenancyClass scope) : Attribute
            {
                public McpTenancyClass Scope { get; } = scope;
                public string Kind { get; set; } = "";
                public string IdArg { get; set; } = "";
                public string Reason { get; set; } = "";
                public string TenantArg { get; set; } = "";
                public string ScopeArg { get; set; } = "";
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

        namespace ScopeFixture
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
                public System.Threading.Tasks.Task<string?> AdmitTenancy(System.IServiceProvider sp, string rpcId, System.Guid userId, Neemle.ApiLite.McpTenancyClass scope, string? tenantArg, string? scopeArg, string? kind, string? idValue) =>
                    System.Threading.Tasks.Task.FromResult<string?>(null);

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
