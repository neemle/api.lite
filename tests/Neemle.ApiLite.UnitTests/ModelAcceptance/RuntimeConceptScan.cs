using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Neemle.ApiLite.Tests;

internal static class RuntimeConceptScan
{
    private const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance
        | BindingFlags.Static | BindingFlags.DeclaredOnly;

    private static readonly string[] Words = ["model", "tenant", "workspace"];

    private static readonly string[] DeclarationNames =
        ["ApiLiteModel", "ApiLiteGate", "ApiLiteFacts", "ApiLiteDenialAudit", "ApiLiteWriteAudit", "McpAccessAttribute",
            "McpAccessClass", "Neemle.ApiLite.Declarations"];

    private static readonly Type[] Mutable =
    [
        typeof(List<>), typeof(Dictionary<,>), typeof(HashSet<>), typeof(SortedSet<>), typeof(SortedDictionary<,>),
        typeof(Queue<>), typeof(Stack<>), typeof(ConcurrentDictionary<,>), typeof(ConcurrentBag<>),
        typeof(ConcurrentQueue<>), typeof(ConcurrentStack<>), typeof(ConditionalWeakTable<,>), typeof(ICollection<>),
        typeof(IList<>), typeof(IDictionary<,>), typeof(ISet<>),
    ];

    private static readonly Type[] AttributeReaders =
        [typeof(CustomAttributeExtensions), typeof(Attribute), typeof(CustomAttributeData)];

    internal static string[] Registries(IEnumerable<Type> types) =>
        [.. types.SelectMany(t => t.GetFields(Declared)
                .Where(f => f.IsStatic && !f.IsLiteral && IsMutable(f.FieldType))
                .Select(f => t.FullName + "." + f.Name))
            .Order(StringComparer.Ordinal)];

    internal static string[] ModelNames(IEnumerable<Type> types, IEnumerable<Type> declarations) =>
        [.. types.Except(declarations)
            .Where(t => Words.Any(w => t.Name.Contains(w, StringComparison.OrdinalIgnoreCase)))
            .Select(t => t.FullName!).Order(StringComparer.Ordinal)];

    internal static string[] Ports(IEnumerable<Type> types) =>
        [.. types.Where(t => (t.IsVisible || t.IsPublic) && (t.IsInterface || (t.IsAbstract && !t.IsSealed)))
            .Where(t => !typeof(Attribute).IsAssignableFrom(t))
            .Select(t => t.Name).Order(StringComparer.Ordinal)];

    internal static string[] DeclarationUses(IEnumerable<Type> types, IReadOnlySet<Type> declarations) =>
        [.. types.Where(t => !declarations.Contains(t))
            .SelectMany(IlScan.Bodies)
            .SelectMany(method => References(method, declarations).Concat(Literals(method)))
            .Order(StringComparer.Ordinal)];

    internal static string[] AttributeReads(IEnumerable<Type> types) =>
        [.. types.SelectMany(IlScan.Bodies)
            .SelectMany(method => IlScan.Members(method).Where(IsAttributeRead)
                .Select(read => method.DeclaringType!.FullName + "." + method.Name + " -> " + read.DeclaringType!.Name
                    + "." + read.Name))
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    private static bool IsMutable(Type type) =>
        type.IsGenericType ? Mutable.Contains(type.GetGenericTypeDefinition())
        : !type.IsArray && type != typeof(string) && typeof(System.Collections.IList).IsAssignableFrom(type);

    private static bool IsAttributeRead(MemberInfo member) =>
        member.Name != ".ctor" && (AttributeReaders.Contains(member.DeclaringType)
            || member.Name.StartsWith("GetCustomAttribute", StringComparison.Ordinal));

    private static IEnumerable<string> References(MethodBase method, IReadOnlySet<Type> declarations) =>
        IlScan.Members(method)
            .Where(member => declarations.Contains(member as Type ?? member.DeclaringType!))
            .Select(member => method.DeclaringType!.FullName + "." + method.Name + " -> " + member.Name);

    private static IEnumerable<string> Literals(MethodBase method) =>
        IlScan.Strings(method)
            .Where(text => DeclarationNames.Any(name => text.Contains(name, StringComparison.Ordinal)))
            .Select(text => method.DeclaringType!.FullName + "." + method.Name + " \"" + text + "\"");
}
