namespace Neemle.ApiLite.Tests;

internal static class SweepModels
{
    private const string Ran = """
        namespace Sweep
        {
            public static class Ran
            {
                public static int Times;

                public static Task<IResult> Saw()
                {
                    Times++;
                    return Task.FromResult(Results.Text("ran"));
                }
            }

        """;

    internal static readonly string Scoped = ModelRestHosts.Usings + ModelRestHosts.LeaseVibe
        + ModelRestHosts.LeaseVibeTypes + Ran + """
            [ApiController]
            public sealed class ScopedController
            {
                [Authorize] [Get("s/{scopeId}")] public Task<IResult> One(Guid scopeId) => Ran.Saw();

                [Authorize] [RequirePermission("p.read")]
                [AuditPermissionDenial("entity", "read", EntityIdRouteParameter = "id")]
                [Get("a/{scopeId}/{id}")]
                public Task<IResult> Audited(Guid scopeId, Guid id) => Ran.Saw();
            }
        }
        """;

    internal static readonly string Numbered = ModelRestHosts.Usings + ModelRestHosts.SecondModels
        + ModelRestHosts.SecondTypes + Ran + """
            [ApiController]
            public sealed class NumberedController
            {
                [Authorize] [Get("p/{projectId}")] public Task<IResult> Project(int projectId) => Ran.Saw();

                [Authorize] [Get("j/{jobId}")] public Task<IResult> Job(long jobId) => Ran.Saw();
            }
        }
        """;
}
