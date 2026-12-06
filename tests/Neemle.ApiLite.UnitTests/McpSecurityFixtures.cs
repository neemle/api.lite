using Microsoft.AspNetCore.Http;

namespace Neemle.ApiLite.Tests;

// The doubles the generated MCP security fixtures call (APIL-27). The fixture assembly references this one, so a test
// reads what the wrapper did from the state below: which actions ran, who the authorizer was asked about and in what order
// the gates were reached.
public static class McpSecurityFixtures
{
    public static readonly List<string> Order = [];
    public static readonly List<string> Asked = [];
    public static readonly List<PermissionDenialAudit> Denials = [];
    public static int Ran;
    public static Func<string, string, Guid?, bool> Decide = (_, _, _) => true;
    public static Func<HttpContext, bool> StageAnswer = _ => true;
    public static string? TenancyRefusal;

    public static void Reset()
    {
        Order.Clear();
        Asked.Clear();
        Denials.Clear();
        Ran = 0;
        Decide = (_, _, _) => true;
        StageAnswer = _ => true;
        TenancyRefusal = null;
    }

    public static void Reached(string gate) => Order.Add(gate);

    public sealed class Authorizer : IAuthorizer
    {
        public Task<bool> HasPermissionAsync(string userId, string permission, Guid? tenantId)
        {
            Order.Add("permission");
            Asked.Add($"{userId}|{permission}|{tenantId}");
            return Task.FromResult(Decide(userId, permission, tenantId));
        }
    }

    public sealed class Audit : IPermissionDenialAudit
    {
        public Task RecordAsync(PermissionDenialAudit audit)
        {
            Denials.Add(audit);
            return Task.CompletedTask;
        }
    }

    public sealed class Stage : IAdmissionStage
    {
        public ValueTask<bool> AdmitAsync(HttpContext ctx)
        {
            Order.Add("stage");
            return ValueTask.FromResult(StageAnswer(ctx));
        }
    }
}
