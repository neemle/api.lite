using Neemle.ApiLite.Generator;
using Microsoft.AspNetCore.Http;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class AccountScopedPermissionDiagnosticTests
{
    private const string MetadataKey = "Neemle.ApiLite.AccountScopedPermissions.v1";
    private const string AccountScoped = "fixture.create";

    [Theory]
    [InlineData("workspaces/{workspaceId}")]
    [InlineData("projects/{projectId}")]
    public void Named_tenant_permissions_are_legal_when_the_authenticated_hook_runs(string route)
    {
        foreach (var permission in new[] { "harness.read", "harness.tenant", "harness.unknown" })
        {
            var diagnostics = Generate(Source(route, permission), includeAuthority: true);
            Assert.DoesNotContain(diagnostics, d => d.Id == "APILITE019");
        }
    }

    [Fact]
    public void Account_scoped_permission_is_legal_on_a_tokenless_route_from_the_referenced_authority()
    {
        var diagnostics = Generate(Source("account", AccountScoped), includeAuthority: true);

        Assert.DoesNotContain(diagnostics, d => d.Id == "APILITE019");
        Assert.DoesNotContain(diagnostics, d => d.Severity == DiagnosticSeverity.Error);
    }

    [Fact]
    public void Account_scoped_permission_is_legal_from_one_well_formed_current_assembly_carrier()
    {
        var source = Source("account", AccountScoped, authority: Metadata(AccountScoped));
        var diagnostics = Generate(source, includeAuthority: false);

        Assert.DoesNotContain(diagnostics, d => d.Id == "APILITE019");
    }

    [Fact]
    public void A_referenced_authority_reads_every_line_of_its_manifest()
    {
        var authority = AuthorityReference(AccountScoped + "\\nfixture.second");
        foreach (var permission in new[] { AccountScoped, "fixture.second" })
        {
            var diagnostics = Generate(Source("account", permission), References.Append(authority));
            Assert.DoesNotContain(diagnostics, d => d.Id == "APILITE019");
        }
    }

    [Fact]
    public void Tokenless_tenant_permissions_have_one_exact_error_for_the_combined_route()
    {
        foreach (var permission in new[] { "harness.unknown", "harness.read", "harness.tenant" })
        {
            var diagnostic = OnlyError(Generate(Source("account", permission), includeAuthority: true));

            Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
            Assert.Equal(
                $"Action 'List' (route '/api/v1/account/things') requires permission '{permission}', but neither "
                + "the authenticated workspace nor project tenant-resolution hook runs. The permission is treated "
                + "as tenant-scoped, so the runtime authorizer would always deny it without a validated workspace.",
                diagnostic.GetMessage());
        }
    }

    [Fact]
    public void Account_scoped_matching_is_ordinal_and_does_not_accept_uppercase()
    {
        var diagnostic = OnlyError(Generate(Source("account", "FIXTURE.CREATE"), includeAuthority: true));

        Assert.Contains("permission 'FIXTURE.CREATE'", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public void Skip_tenant_resolution_refuses_a_tenant_permission_even_with_a_literal_tenant_token()
    {
        var source = Source("admin/{workspaceId}", "harness.tenant", skipTenantResolution: true);
        var diagnostic = OnlyError(Generate(source, includeAuthority: true));

        Assert.Equal(
            "Action 'List' (route '/api/v1/admin/{workspaceId}/things') requires permission 'harness.tenant', "
            + "but neither the authenticated workspace nor project tenant-resolution hook runs. The permission "
            + "is treated as tenant-scoped, so the runtime authorizer would always deny it without a validated "
            + "workspace.",
            diagnostic.GetMessage());
    }

    [Theory]
    [InlineData("")]
    [InlineData("[assembly: System.Reflection.AssemblyMetadata(\"Neemle.ApiLite.AccountScopedPermissions.v1\", "
        + "\" fixture.create\")]\n")]
    [InlineData("[assembly: System.Reflection.AssemblyMetadata(\"Neemle.ApiLite.AccountScopedPermissions.v1\", "
        + "\"fixture.create\\n\")]\n")]
    [InlineData("[assembly: System.Reflection.AssemblyMetadata(\"Neemle.ApiLite.AccountScopedPermissions.v1\", "
        + "\"fixture.create\\nfixture.create\")]\n")]
    public void Missing_or_malformed_authority_fails_closed(string authority)
    {
        var diagnostic = OnlyError(Generate(
            Source("account", AccountScoped, authority: authority), includeAuthority: false));

        Assert.Contains("permission 'fixture.create'", diagnostic.GetMessage(), StringComparison.Ordinal);
    }

    [Fact]
    public void Duplicate_current_authority_fails_closed()
    {
        var authority = Metadata(AccountScoped) + Metadata(AccountScoped);
        var source = Source("account", AccountScoped, authority: authority);

        Assert.Equal("APILITE019", OnlyError(Generate(source, includeAuthority: false)).Id);
    }

    [Fact]
    public void Current_and_referenced_authorities_are_ambiguous_and_fail_closed()
    {
        var source = Source("account", AccountScoped, authority: Metadata(AccountScoped));

        Assert.Equal("APILITE019", OnlyError(Generate(source, includeAuthority: true)).Id);
    }

    private static Diagnostic OnlyError(Diagnostic[] diagnostics)
    {
        var diagnostic = Assert.Single(diagnostics, d => d.Id == "APILITE019");
        Assert.Single(diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        return diagnostic;
    }

    private static Diagnostic[] Generate(string source, bool includeAuthority) =>
        Generate(source, includeAuthority ? References.Append(Authority.Value) : References);

    private static Diagnostic[] Generate(string source, IEnumerable<MetadataReference> references) =>
        [.. GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("AccountScopedHarness", source, references, nullable: false),
            new ApiGenerator()).Diagnostics];

    private static string Source(
        string route, string permission, bool skipTenantResolution = false, string authority = "") => $$"""
        using System;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;

        {{authority}}
        namespace AccountScopedHarness;

        [ApiController("{{route}}"{{(skipTenantResolution ? ", SkipTenantResolution = true" : "")}})]
        public sealed class Controller
        {
            [Get("things")]
            [RequirePermission("{{permission}}")]
            public Task<IResult> List([CurrentUser] Guid userId{{RouteParameter(route)}}) =>
                Task.FromResult(Results.Ok());
        }
        """;

    private static string RouteParameter(string route)
    {
        if (route.Contains("{workspaceId}", StringComparison.Ordinal)) return ", Guid workspaceId";
        return route.Contains("{projectId}", StringComparison.Ordinal) ? ", Guid projectId" : "";
    }

    private static string Metadata(string value) =>
        $"[assembly: System.Reflection.AssemblyMetadata(\"{MetadataKey}\", \"{value}\")]\n";

    private static readonly Lazy<MetadataReference> Authority = new(() => AuthorityReference(AccountScoped));

    private static MetadataReference AuthorityReference(string manifest)
    {
        var compilation = CSharpCompilation.Create(
            "AuthorityCarrier_" + Guid.NewGuid().ToString("N"),
            [CSharpSyntaxTree.ParseText(Metadata(manifest) + "namespace AuthorityCarrier { public static class Anchor { } }")],
            GeneratorCompileHarness.FrameworkReferences(),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var stream = new MemoryStream();
        var emit = compilation.Emit(stream);
        Assert.True(emit.Success, string.Join(" | ", emit.Diagnostics.Select(d => d.ToString())));
        return MetadataReference.CreateFromImage(stream.ToArray());
    }

    private static readonly MetadataReference[] References =
        GeneratorCompileHarness.PlatformReferencesWith(
        [
            typeof(ApiControllerAttribute).Assembly.Location,
            typeof(IResult).Assembly.Location,
            typeof(Results).Assembly.Location,
        ]);
}
