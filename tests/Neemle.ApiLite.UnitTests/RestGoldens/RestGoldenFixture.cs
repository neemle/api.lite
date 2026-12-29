using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;

namespace Neemle.ApiLite.Tests;

// APIL-215: one assembly that holds every REST shape the generators treat on their own, and the two outputs of it
// that are pinned whole: the generated endpoint source and the composed OpenAPI document. The fixture is self-contained
// and reads no shared fixture, so only a change of the generators, the runtime or this file can move a golden.
internal static class RestGoldenFixture
{
    private const string Source = """
        #nullable enable
        using System;
        using System.Collections.Generic;
        using System.Threading;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Declarations;
        using Neemle.ApiLite.Validation;

        [assembly: ApiRoutePrefix("/api/golden")]
        [assembly: ApiLiteModel("tenantId", typeof(Guid), typeof(Golden.Access),
            Reach = nameof(Golden.Access.CanAccessTenant), Permission = nameof(Golden.Access.TenantPermission))]
        [assembly: ApiLiteModel("scopeId", typeof(Guid), typeof(Golden.Access),
            Reach = nameof(Golden.Access.CanAccessScope), Parent = "tenantId",
            ParentOf = nameof(Golden.Access.ScopeTenantId))]
        [assembly: ApiLiteGate(typeof(Golden.TenantKeyedAttribute), Model = "tenantId",
            Method = nameof(Golden.Access.TenantKeyed))]
        [assembly: ApiLiteGate(typeof(Golden.ScopeMutateAttribute), Model = "scopeId",
            Method = nameof(Golden.Access.CanMutateScope))]
        [assembly: ApiLiteFacts(typeof(Golden.Facts))]
        [assembly: ApiLiteDenialAudit(typeof(Golden.Audit), nameof(Golden.Audit.Record))]
        [assembly: System.Reflection.AssemblyMetadata("Neemle.ApiLite.ModelFreePermissions.v1",
            "notes.write\nnotes.purge")]

        namespace Golden
        {
            public sealed class TenantKeyedAttribute(string key) : Attribute { public string Key { get; } = key; }

            public sealed class ScopeMutateAttribute : Attribute { }

            public sealed class Access
            {
                public Task<bool> CanAccessTenant(Guid caller, Guid id) => Task.FromResult(true);
                public Task<bool> CanAccessScope(Guid caller, Guid id) => Task.FromResult(true);
                public Task<bool> CanMutateScope(Guid caller, Guid id) => Task.FromResult(true);
                public Task<bool> TenantKeyed(Guid caller, Guid id, string key) => Task.FromResult(true);
                public Task<bool> TenantPermission(Guid caller, Guid id, string permission) => Task.FromResult(true);
                public Task<Guid?> ScopeTenantId(Guid id) => Task.FromResult<Guid?>(id);
            }

            public sealed class Facts
            {
                public Guid? TenantId { get; set; }
                public Guid? ScopeId { get; set; }
                public static Facts Of(HttpContext context) => new();
            }

            public sealed class Audit
            {
                public Task Record(Guid actor, string entityType, Guid entityId, string attempted, Guid tenantId) =>
                    Task.CompletedTask;
            }

            public sealed class UniqueViolation : Exception { }

            public sealed class Store { }

            public sealed record Token(string Owner);

            public enum Phase { Open, Closed }

            public static class Limits
            {
                public const int Top = 40;
            }

            public sealed record Part([property: Required] string Label, DateTime? Due);

            public sealed record NewItem(
                [property: Required, MaxLength(40)] string Name,
                [property: Email] string? Mail,
                [property: MinLength(2)] string? Code,
                [property: Minimum(1), ApiParam("how many")] int Count,
                [property: Valid] Part? Part,
                IReadOnlyList<string>? Tags,
                Phase Phase);

            public sealed record Note(string Text);

            public sealed record Item(Guid Id, string Name, int Count, Part? Part);

            // Route prefix opted in by a controller prefix.
            [ApiController("items")]
            public sealed class ItemsController
            {
                public ItemsController(Store store) { }

                private static Task<Outcome<Item>> Ran() => null!;

                [Get("{id}")]
                public Task<Outcome<Item>> Read(
                    Guid id, int? page, string? q, HttpContext context, CancellationToken cancellationToken) => Ran();

                [Post("")]
                public Task<Outcome<Item>> Create(NewItem body) => Ran();

                [Put("{id}")]
                public Task<Outcome<Item>> Replace([CurrentUser] Guid user, Guid id, NewItem body) => Ran();

                [Authorize]
                [Delete("{number}")]
                public Task<IResult> Remove(int number, [CurrentPat] Token? token, CancellationToken cancellationToken) =>
                    null!;

                [Authorize(Scheme = "bearer")]
                [Get("search")]
                public Task<IResult> Search(
                    [CurrentUser] string user,
                    [ApiParam("words", MinLength = 2, MaxLength = 40)] string q,
                    [ApiParam("state", Values = new[] { "open", "closed" })] string? state,
                    [ApiParam("limit", Minimum = 1, Maximum = 100)] int limit,
                    [ApiParam("phase", ValuesFrom = typeof(Phase))] string? phase,
                    [ApiParam("at most {Top}", NumbersFrom = typeof(Limits))] int? offset,
                    [ApiParam("parent", Format = "uuid")] string? parent,
                    bool? archived,
                    long since,
                    [ApiParam("ratio", Minimum = 0.5, Maximum = 1.5)] double? ratio,
                    float? part,
                    decimal? price,
                    DateTime? after,
                    DateOnly? day,
                    Guid? owner,
                    IReadOnlyList<string> tags,
                    [ApiParam("kind", Single = true, Values = new[] { "a", "b" })] IReadOnlyList<string> kind) => null!;
            }

            // No route prefix: the routes are served as written.
            [ApiController]
            public sealed class PlainController
            {
                [Get("plain/{name}")]
                public Task<IResult> Read([ApiParam("name", MinLength = 1, MaxLength = 8)] string name) => null!;

                // Protected by its permission alone: no [Authorize] and no [CurrentUser].
                [RequirePermission("notes.write")]
                [Post("plain/notes")]
                public Task<IResult> Write(Note body) => null!;

                [RequirePermission("notes.purge")]
                [Delete("/plain/notes/{number}")]
                public Task<IResult> Purge(long number) => null!;
            }

            // Route prefix opted in by Versioned alone, and [Authorize] on the class.
            [Authorize]
            [ApiController(Versioned = true)]
            public sealed class OwnedController
            {
                [Get("owned")]
                public Task<Outcome<Item>> List() => null!;

                [Put("owned/{key}")]
                public Task<IResult> Rename(string key, Note body) => null!;
            }

            [ApiController("tenants/{tenantId}")]
            public sealed class TenantsController
            {
                [Authorize]
                [RequirePermission("tenant.read")]
                [AuditPermissionDenial("tenant", "read")]
                [Get("report")]
                public Task<Outcome<Item>> Report(Guid tenantId) => null!;

                [RequirePermission("tenant.write")]
                [Put("name")]
                public Task<IResult> Rename(Guid tenantId, Note body) => null!;

                [Authorize]
                [TenantKeyed("billing")]
                [Get("billing")]
                public Task<IResult> Billing([CurrentUser] Guid user, Guid tenantId) => null!;
            }

            // A child model: its parent chain is read and every level is stamped on the facts.
            [ApiController("scopes")]
            public sealed class ScopesController
            {
                [Authorize]
                [Get("{scopeId}")]
                public Task<Outcome<Item>> Read(Guid scopeId) => null!;

                [Authorize]
                [ScopeMutate]
                [RequirePermission("scope.delete")]
                [AuditPermissionDenial("rule", "delete", EntityIdRouteParameter = "ruleId")]
                [Delete("{scopeId}/rules/{ruleId}")]
                public Task<IResult> Delete(Guid scopeId, Guid ruleId) => null!;
            }

            // The routes name model tokens and no model gate runs.
            [ApiController("skipped", SkipResourceGates = true)]
            public sealed class SkippedController
            {
                [Authorize]
                [Get("{scopeId}")]
                public Task<IResult> Read(Guid scopeId) => null!;

                [RequirePermission("notes.write")]
                [Post("{tenantId}")]
                public Task<IResult> Write(Guid tenantId, Note body) => null!;
            }
        }
        """;

    private static readonly Lazy<GeneratorCompileHarness.Outcome> Generated = new(Generate);

    private static readonly Lazy<string> Document = new(Compose);

    internal static GeneratorCompileHarness.Outcome Run => Generated.Value;

    // The two texts are read apart, so that what breaks the reading of one never hides the difference of the other.
    // Both come from the generated source and nothing is emitted, so a change after which that source no longer compiles
    // still shows its first differing line. That it compiles is a test of its own.
    internal static class Output
    {
        internal static string Endpoints => Run.Output.SyntaxTrees
            .Single(t => t.FilePath.EndsWith(EndpointRuntimeHarness.EndpointsFile, StringComparison.Ordinal))
            .ToString();

        internal static string OpenApi => Document.Value;
    }

    private static GeneratorCompileHarness.Outcome Generate()
    {
        // The test assemblies are left out: nothing they declare may reach the fixture.
        var references = GeneratorCompileHarness.PlatformReferences(path =>
            Path.GetFileName(path) is "Neemle.ApiLite.UnitTests.dll" or "Neemle.ApiLite.TestSupport.dll");
        var compilation = GeneratorCompileHarness.Compile(
            "RestGoldenFixture", [GeneratorCompileHarness.Parse(Source)], references);
        return GeneratorCompileHarness.Run(
            compilation,
            new BuildProperties(new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["build_property.ApiLiteUniqueViolationCatch"] = "catch (global::Golden.UniqueViolation)",
            }),
            new ApiGenerator(), new OpenApiGenerator(), new ValidationGenerator(), new JsonCodecGenerator());
    }

    private static string Compose()
    {
        // Found by its suffix: the rest of the name is the generator's to choose, and the endpoint golden pins it.
        var fragments = Run.Output
            .GetSymbolsWithName(name => name.EndsWith("OpenApi", StringComparison.Ordinal), SymbolFilter.Type)
            .OfType<INamedTypeSymbol>()
            .Single();
        string Constant(string name) =>
            (string)fragments.GetMembers(name).OfType<IFieldSymbol>().Single().ConstantValue!;

        return OpenApiDocument.Compose(
            new OpenApiInfo("golden", "1"), Constant("Paths"), Constant("Schemas"),
            // Two schemes, so that an action restricted to one of them reads differently from an unrestricted one.
            [new OpenApiSecurityScheme("bearer", "http", "bearer"), new OpenApiSecurityScheme("key", "http", "basic")]);
    }
}
