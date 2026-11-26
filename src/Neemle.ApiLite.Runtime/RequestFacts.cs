using Microsoft.AspNetCore.Http;

namespace Neemle.ApiLite;

public sealed class RequestFacts
{
    private static readonly object Key = new();

    public Guid? TenantId { get; set; }

    public Guid? ProjectId { get; set; }

    public static RequestFacts Of(HttpContext ctx)
    {
        if (ctx.Items.TryGetValue(Key, out var stored) && stored is RequestFacts facts) return facts;
        var created = new RequestFacts();
        ctx.Items[Key] = created;
        return created;
    }
}
