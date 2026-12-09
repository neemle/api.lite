using System.Reflection;
using Xunit;

namespace Neemle.ApiLite.Tests;

// AC5 of APIL-81: a signal carries no data. The public members of the signal types are listed here and compared with
// the expected set; none takes or returns a tool name, a spec or a snapshot, and the only kind is ToolsChanged.
[Trait("Layer", "Unit")]
public class McpChangeSignalSurfaceTests
{
    private const BindingFlags Declared =
        BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    private static string[] Members(Type type) =>
    [
        .. type.GetMembers(Declared)
            .Where(x => x is not MethodInfo { IsSpecialName: true } && x is not Type)
            .Select(x => x switch
            {
                ConstructorInfo c => $".ctor({Parameters(c.GetParameters())})",
                MethodInfo m => $"{m.ReturnType.Name} {m.Name}({Parameters(m.GetParameters())})",
                PropertyInfo p => $"{p.PropertyType.Name} {p.Name}",
                FieldInfo f => $"{f.FieldType.Name} {f.Name}",
                _ => x.ToString()!,
            })
            .Order(StringComparer.Ordinal),
    ];

    private static string[] Sorted(params string[] members) => [.. members.Order(StringComparer.Ordinal)];

    private static string Parameters(ParameterInfo[] parameters) =>
        string.Join(", ", parameters.Select(x => x.ParameterType.Name));

    [Fact(DisplayName = "[APIL-81][SEC][UC-044] AC5 the public members of the signal port, its kind and its in-memory "
                        + "adapter equal the expected set: no tool name, no schema, no data")]
    public void The_public_members_are_the_expected_set()
    {
        Assert.Equal(
            Sorted("Void Publish(McpSignalKind)", "IDisposable Subscribe(Action`1)"),
            Members(typeof(IMcpChangeSignal)));
        Assert.Equal(["ToolsChanged"], Enum.GetNames<McpSignalKind>());
        Assert.Equal(
            Sorted(
                ".ctor(Int32)", "Int32 DefaultPendingLimit", "Int64 DroppedCount", "Int64 FailedCount",
                "Void Publish(McpSignalKind)", "Int32 SubscriberCount", "IDisposable Subscribe(Action`1)"),
            Members(typeof(InMemoryMcpChangeSignal)));
        Assert.Equal(
            [typeof(IMcpChangeSignal)], typeof(InMemoryMcpChangeSignal).GetInterfaces());
    }

    [Fact(DisplayName = "[APIL-81][SEC][UC-044] AC5 no public member of the signal types takes or returns a string, a "
                        + "tool spec, a snapshot or a runtime tool")]
    public void No_signal_member_carries_tool_data()
    {
        var forbidden = new[] { typeof(string), typeof(McpToolSpec), typeof(McpToolSnapshot), typeof(McpRuntimeTool) };
        var types = new[] { typeof(IMcpChangeSignal), typeof(InMemoryMcpChangeSignal) };

        var carried = new List<Type>();
        foreach (var type in types)
        {
            foreach (var method in type.GetMethods(Declared))
            {
                carried.Add(method.ReturnType);
                carried.AddRange(method.GetParameters().Select(x => x.ParameterType));
            }
            foreach (var constructor in type.GetConstructors(Declared))
                carried.AddRange(constructor.GetParameters().Select(x => x.ParameterType));
            carried.AddRange(type.GetProperties(Declared).Select(x => x.PropertyType));
        }

        Assert.DoesNotContain(carried, x => forbidden.Contains(x));
    }
}
