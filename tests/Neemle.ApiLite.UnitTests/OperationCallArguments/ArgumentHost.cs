namespace Neemle.ApiLite.Tests;

internal static class ArgumentHost
{
    internal const string Source = Declarations + Services + Routes + Queries + Limits + Callers + Guarded;

    private const string Declarations = """
        #nullable enable
        using System;
        using System.Collections;
        using System.Collections.Generic;
        using System.Globalization;
        using System.Linq;
        using System.Threading;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Declarations;
        using Neemle.ApiLite.Tests;

        [assembly: System.Reflection.AssemblyMetadata("Neemle.ApiLite.ModelFreePermissions.v1", "args.read")]
        [assembly: ApiLiteModel("tenantId", typeof(Guid), typeof(Shop.Access),
            Reach = nameof(Shop.Access.Reach), Permission = nameof(Shop.Access.Permitted))]
        [assembly: ApiLiteDenialAudit(typeof(Shop.Trail), nameof(Shop.Trail.Record))]

        """;

    private const string Services = """
        namespace Shop
        {
            public sealed class Pat { }

            public sealed class Access(OperationScript script, GateVerdicts verdicts)
            {
                public Task<bool> Reach(Guid caller, Guid id)
                {
                    script.Log.Add("reach " + id);
                    return Task.FromResult(verdicts.Grants("reach"));
                }

                public Task<bool> Permitted(Guid caller, Guid id, string permission)
                {
                    script.Log.Add("permission " + permission + " " + id);
                    return Task.FromResult(verdicts.Grants("permission"));
                }
            }

            public sealed class Authorizer(OperationScript script, GateVerdicts verdicts) : IAuthorizer
            {
                public Task<bool> HasPermissionAsync(string userId, string permission)
                {
                    script.Log.Add("authorizer " + permission);
                    return Task.FromResult(verdicts.Grants("authorizer"));
                }
            }

            public sealed class Trail(OperationScript script)
            {
                public Task Record(Guid actor, string entityType, Guid entityId, string attempted, Guid tenantId)
                {
                    script.Log.Add("audit " + actor + " " + entityType + " " + entityId + " " + attempted + " "
                        + tenantId);
                    return Task.CompletedTask;
                }
            }

            public static class Seen
            {
                public static Task<Outcome<int>> Ran(params object?[] values)
                {
                    OperationScript.Current.Log.Add("args " + string.Join("|", values.Select(Show)));
                    return OperationScript.Current.Answer(1);
                }

                private static string Show(object? value) => value switch
                {
                    null => "null",
                    string text => "'" + text + "'",
                    DateTime at => at.ToString("o", CultureInfo.InvariantCulture) + " " + at.Kind,
                    IFormattable number => number.ToString(null, CultureInfo.InvariantCulture),
                    IEnumerable many => "[" + string.Join(",", many.Cast<object?>().Select(Show)) + "]",
                    _ => value.ToString()!,
                };
            }
        }

        """;

    private const string Routes = """
        namespace Shop
        {
            [ApiController("routes")]
            public sealed class RoutesController
            {
                public RoutesController(OperationScript script) => script.Log.Add("controller");

                [Grpc] [Get("numbers/{i:int}/{l:long}/{d:double}/{f:float}/{m:decimal}")]
                public Task<Outcome<int>> Numbers(int i, long l, double d, float f, decimal m) =>
                    Seen.Ran(i, l, d, f, m);

                [Soap] [Get("others/{g:guid}/{b:bool}/{when}/{day}/{s}")]
                public Task<Outcome<int>> Others(Guid g, bool b, DateTime when, DateOnly day, string s) =>
                    Seen.Ran(g, b, when, day, s);

                [Grpc] [Get("named/{name:required}/{tag}")]
                public Task<Outcome<int>> Named(string name, string? tag) => Seen.Ran(name, tag);

                [Grpc] [Get("optional/{id?}")]
                public Task<Outcome<int>> Optional(string? id) => Seen.Ran(id);

                [Grpc] [Get("maybe/{number:int?}")]
                public Task<Outcome<int>> Maybe(int? number) => Seen.Ran(number);

                [Grpc] [Get("files/{**path}")]
                public Task<Outcome<int>> Files(string path) => Seen.Ran(path);

                [Grpc] [Get("pages/{page:int=7}/{lang=en}")]
                public Task<Outcome<int>> Pages(int page, string lang) => Seen.Ran(page, lang);

                [Grpc] [Get("kept/{**path:required}")]
                public Task<Outcome<int>> Kept(string path) => Seen.Ran(path);

                [Grpc] [Get("priced/{price:decimal?}")]
                public Task<Outcome<int>> Priced(decimal? price) => Seen.Ran(price);

                [Grpc] [Get("loose/{id}/{request}/{ct}/{error}")]
                public Task<Outcome<int>> Loose(object id, string request, string ct, string error) =>
                    Seen.Ran(id, request, ct, error);
            }
        }

        """;

    private const string Queries = """
        namespace Shop
        {
            [ApiController("queries")]
            public sealed class QueriesController
            {
                public QueriesController(OperationScript script) => script.Log.Add("controller");

                [Grpc] [Get("numbers")]
                public Task<Outcome<int>> Numbers(int i, long l, double d, float f, decimal m) =>
                    Seen.Ran(i, l, d, f, m);

                [Soap] [Get("others")]
                public Task<Outcome<int>> Others(Guid g, bool b, DateTime when, DateOnly day, string s) =>
                    Seen.Ran(g, b, when, day, s);

                [Grpc] [Get("optional")]
                public Task<Outcome<int>> Optional(int? i, string? s, IReadOnlyList<string> many, Guid? g, bool? b) =>
                    Seen.Ran(i, s, many, g, b);

                [Grpc] [Get("later")]
                public Task<Outcome<int>> Later(long? l, double? d, float? f, decimal? m, DateTime? when) =>
                    Seen.Ran(l, d, f, m, when);

                [Grpc] [Get("defaulted")]
                public Task<Outcome<int>> Defaulted(DateOnly? day, int? page = 5) => Seen.Ran(day, page);

                [Grpc] [Get("names")]
                public Task<Outcome<int>> Names(string request, int ct, string? error) => Seen.Ran(request, ct, error);
            }
        }

        """;

    private const string Limits = """
        namespace Shop
        {
            [ApiController("limits")]
            public sealed class LimitsController
            {
                public LimitsController(OperationScript script) => script.Log.Add("controller");

                [Grpc] [Get("numbers")]
                public Task<Outcome<int>> Numbers(
                    [ApiParam("i", Minimum = 1, Maximum = 10)] int i,
                    [ApiParam("d", Minimum = 0.5, Maximum = 2.5)] double d,
                    [ApiParam("l", Minimum = 1)] long? l,
                    [ApiParam("m", Maximum = 9.5)] decimal m,
                    [ApiParam("f", Minimum = 0.25, Maximum = 0.5)] float f) => Seen.Ran(i, d, l, m, f);

                [Soap] [Get("texts")]
                public Task<Outcome<int>> Texts(
                    [ApiParam("kind", Values = new[] { "a", "b" })] string kind,
                    [ApiParam("code", MinLength = 2, MaxLength = 4)] string code,
                    [ApiParam("reference", Format = "uuid")] string? reference,
                    [ApiParam("day", Format = "date")] string? day,
                    [ApiParam("tags", Single = true, MaxLength = 3)] IReadOnlyList<string> tags) =>
                    Seen.Ran(kind, code, reference, day, tags);

                [Grpc] [Get("many")]
                public Task<Outcome<int>> Many([ApiParam("many", Values = new[] { "x" })] IReadOnlyList<string> many) =>
                    Seen.Ran(many);

                [Grpc] [Get("ranged/{code}")]
                public Task<Outcome<int>> Ranged([ApiParam("code", MinLength = 2, MaxLength = 4)] string code) =>
                    Seen.Ran(code);
            }
        }

        """;

    private const string Callers = """
        namespace Shop
        {
            [ApiController("callers")]
            public sealed class CallersController
            {
                public CallersController(OperationScript script) => script.Log.Add("controller");

                [Grpc] [Get("who")]
                public Task<Outcome<int>> Who([CurrentUser] Guid user, [CurrentPat] Pat? pat) => Seen.Ran(user, pat);

                [Soap] [Get("subject/{id}")]
                public Task<Outcome<int>> Subject([CurrentPat] Pat? pat, Guid id, [CurrentUser] string user,
                    CancellationToken cancellation, int page)
                {
                    OperationScript.Current.Token = cancellation;
                    return Seen.Ran(pat, id, user, page);
                }
            }
        }

        """;

    private const string Guarded = """
        namespace Shop
        {
            [Authorize]
            [ApiController("guarded")]
            public sealed class GuardedController
            {
                public GuardedController(OperationScript script) => script.Log.Add("controller");

                [Grpc] [RequirePermission("args.read")] [Get("free/{id}")]
                public Task<Outcome<int>> Free(Guid id, [ApiParam("size", Minimum = 1)] int size) => Seen.Ran(id, size);

                [Grpc] [RequirePermission("notes.read")] [AuditPermissionDenial("note", "read",
                    EntityIdRouteParameter = "id")] [Get("t/{tenantId}/n/{id}")]
                public Task<Outcome<int>> Noted(Guid id, [ApiParam("size", Minimum = 1)] int size) =>
                    Seen.Ran(id, size);

                [Grpc] [RequirePermission("notes.read")] [AuditPermissionDenial("tenant", "read",
                    EntityIdRouteParameter = "tenantId")] [Get("t/{tenantId}")]
                public Task<Outcome<int>> Tenanted(Guid tenantId, int size) => Seen.Ran(tenantId, size);

                [Grpc] [RequirePermission("notes.read")] [AuditPermissionDenial("tenant", "read",
                    EntityIdRouteParameter = "tenantId")] [Get("t/{tenantId}/v/{view}")]
                public Task<Outcome<int>> Viewed(Guid tenantId, int size) => Seen.Ran(tenantId, size);
            }
        }
        """;
}
