using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite.Tests;

internal sealed class McpChecks : IAuthorizer, IAdmissionStage
{
    internal List<string> Asked { get; } = [];

    internal string? Denying { get; set; }

    internal string? Throwing { get; set; }

    internal bool Answering { get; init; }

    internal int GateAdmits { get; init; } = int.MaxValue;

    internal McpToolSecurity Security(McpToolAccess access) => new(access, GateAsync);

    internal IServiceCollection Into(IServiceCollection services) =>
        services.AddSingleton<IAuthorizer>(this).AddSingleton<IAdmissionStage>(this);

    public Task<bool> HasPermissionAsync(string userId, string permission) => Task.FromResult(Verdict("permission"));

    public async ValueTask<bool> AdmitAsync(HttpContext ctx)
    {
        var admitted = Verdict("stage");
        if (admitted || !Answering) return admitted;
        ctx.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        await ctx.Response.Body.WriteAsync("slow down"u8.ToArray());
        return false;
    }

    private Task<bool> GateAsync(McpToolInvocation call) =>
        Task.FromResult(Verdict("gate") && Asked.Count(x => x == "gate") <= GateAdmits);

    private bool Verdict(string check)
    {
        Asked.Add(check);
        return Throwing == check ? throw new InvalidOperationException("the check failed") : Denying != check;
    }
}
