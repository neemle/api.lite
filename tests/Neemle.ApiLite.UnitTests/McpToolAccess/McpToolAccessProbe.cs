using System.Reflection;
using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite.Tests;

internal static class McpToolAccessProbe
{
    private static readonly PropertyInfo ToolAccess = typeof(McpHost).GetProperty(
        "ToolAccess", BindingFlags.Instance | BindingFlags.NonPublic)!;

    internal static IReadOnlyDictionary<string, McpGeneratedToolAccess> Table(McpHost host) =>
        (IReadOnlyDictionary<string, McpGeneratedToolAccess>)ToolAccess.GetValue(host)!;

    internal static IReadOnlyDictionary<string, McpGeneratedToolAccess> Table(
        McpSecurityHarness.Built built) =>
        Table(built.Registration.Create(new ServiceCollection().BuildServiceProvider()));
}
