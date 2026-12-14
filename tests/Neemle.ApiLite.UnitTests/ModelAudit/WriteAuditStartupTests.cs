using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-190 AC8: the service of the declared write-audit method is a start-up requirement of every tool that names
// Audit, so a host that forgets to register it fails at start-up, naming the tool, not after the write ran.
[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class WriteAuditStartupTests
{
    private static IServiceProviderIsService Registered(params Type[] services)
    {
        var collection = new ServiceCollection();
        foreach (var service in services) collection.AddSingleton(service);
        return collection.BuildServiceProvider().GetRequiredService<IServiceProviderIsService>();
    }

    private static Type Type(string name) => WriteAuditHosts.Shared.Value.Assembly.GetType(name)!;

    [Fact(DisplayName = "an unregistered write-audit service is named at start-up with each tool that files through it, "
        + "and the tools that file no row are not named")]
    public void An_unregistered_service_is_named_with_its_tools()
    {
        var registration = WriteAuditHosts.Shared.Value.Registration;

        var missing = ApiLiteExtensions.Missing(Registered(Type("WaAccess")), [], [registration]);

        var line = Assert.Single(missing, m => m.StartsWith("- WaAudit, needed by ", StringComparison.Ordinal));
        Assert.Contains("WaTools.Create (MCP tool w.create)", line, StringComparison.Ordinal);
        Assert.Contains("WaTools.Nested (MCP tool w.nested)", line, StringComparison.Ordinal);
        Assert.DoesNotContain("w.read", line, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "start-up passes once the service is registered")]
    public void A_registered_service_is_not_missing()
    {
        var registration = WriteAuditHosts.Shared.Value.Registration;

        var missing = ApiLiteExtensions.Missing(Registered(Type("WaAccess"), Type("WaAudit")), [], [registration]);

        Assert.DoesNotContain(missing, m => m.Contains("WaAudit", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "a host whose tools name no Audit requires no write-audit service")]
    public void A_host_without_audited_tools_requires_none()
    {
        var built = ModelMcpRun.Compile(WriteAuditHosts.Source(WriteAuditHosts.Tool("")));

        Assert.DoesNotContain("WaAudit", built.RegistrationText, StringComparison.Ordinal);
    }
}
