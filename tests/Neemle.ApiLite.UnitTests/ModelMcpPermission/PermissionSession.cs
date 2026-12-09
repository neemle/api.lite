using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite.Tests;

internal sealed class PermissionSession
{
    internal static readonly Guid Parent = Guid.Parse("11111111-1111-1111-1111-111111111111");

    internal static readonly Guid Caller = Guid.Parse("99999999-9999-9999-9999-999999999999");

    private readonly ServiceProvider provider;
    private readonly ModelMcpRun.Built built;

    internal PermissionSession(ModelMcpRun.Built built, bool stage = true)
    {
        this.built = built;
        var services = new ServiceCollection();
        services.AddSingleton(Type("PmAccess"));
        services.AddSingleton(Type("PmRootAccess"));
        services.AddSingleton(Type("PmAudit"));
        services.AddSingleton(typeof(IAuthorizer), Type("PmAuthorizer"));
        if (stage) services.AddSingleton(typeof(IAdmissionStage), Type("PmStage"));
        provider = services.BuildServiceProvider();
        Type("PmLog").GetMethod("Reset")!.Invoke(null, null);
        Act("Ran", 0);
    }

    internal List<string> Entries => (List<string>)Log("Entries");

    internal HashSet<string> Denied => (HashSet<string>)Log("Denied");

    internal Dictionary<Guid, Guid?> ScopeTenants => (Dictionary<Guid, Guid?>)Log("ScopeTenants");

    internal int Ran => (int)built.Assembly.GetType("Mm.Act")!.GetField("Ran")!.GetValue(null)!;

    internal void SetLog(string field, object? value) => Type("PmLog").GetField(field)!.SetValue(null, value);

    internal McpSecurityHarness.Answer Call(string tool, string arguments)
    {
        using var request = JsonDocument.Parse(
            $$$"""
            {"jsonrpc":"2.0","id":2,"method":"tools/call",
            "params":{"name":"{{{tool}}}","arguments":{{{arguments}}}}}
            """);
        var wire = built.Registration.Create(provider)
            .AnswerAsync(
                "tools/call", request.RootElement.Clone(), "2", new McpCaller(Caller.ToString()), provider,
                new ApiLiteOptions())
            .GetAwaiter().GetResult();
        return McpSecurityHarness.Read(wire);
    }

    private Type Type(string name) => built.Assembly.GetType(name)!;

    private object Log(string field) => Type("PmLog").GetField(field)!.GetValue(null)!;

    private void Act(string field, object value) =>
        built.Assembly.GetType("Mm.Act")!.GetField(field)!.SetValue(null, value);
}
