using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Text.RegularExpressions;
using Xunit;
using static System.StringComparison;
using static Neemle.ApiLite.Tests.ValidationNestedFixture;
using static Neemle.ApiLite.Tests.ValidationWatchdog;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ValidationNestedCollectionBclTests
{
    private const string Line = "public sealed class Line { [Required] public string? Name { get; set; } }\n";

    public sealed class Proxy
    {
        public Proxy() { }
    }

    private static readonly Type[] Taken = [typeof(List<>), typeof(IReadOnlyList<>), typeof(IReadOnlyCollection<>)];

    private static readonly Type[] Homes =
    [
        typeof(List<>), typeof(ConcurrentBag<>), typeof(ImmutableArray<>), typeof(Collection<>), typeof(ILookup<,>),
        typeof(HashSet<>), typeof(IAsyncEnumerable<>),
    ];

    private static string Name(Type open)
    {
        var arguments = open.GetGenericArguments().Length == 2 ? "string, Probe.Line" : "Probe.Line";
        return "global::" + open.FullName![..open.FullName!.IndexOf('`')] + "<" + arguments + ">";
    }

    private static bool Usable(Type type)
    {
        if (!type.IsPublic || !type.IsGenericTypeDefinition || type.IsByRefLike || type.IsNested) return false;
        if (type.IsAbstract && type.IsSealed) return false;
        var arity = type.GetGenericArguments().Length;
        if (arity is not (1 or 2) || Taken.Contains(type)) return false;
        try
        {
            var proxy = type.MakeGenericType(arity == 2 ? [typeof(string), typeof(Proxy)] : [typeof(Proxy)]);
            return type == typeof(IEnumerable<>) || proxy.GetInterfaces().Any(i => i.IsGenericType
                && i.GetGenericTypeDefinition() == typeof(IEnumerable<>));
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static Type[] Collections() => [.. Homes.Select(home => home.Assembly).Distinct()
        .SelectMany(assembly => assembly.GetExportedTypes()).Where(Usable)
        .OrderBy(type => type.FullName, StringComparer.Ordinal)];

    [Fact(DisplayName = "[SEC][UC-025] every other public generic collection type of the runtime's collection "
                        + "libraries is refused as a [Valid] member, once, with no cascade")]
    public void Every_other_collection_type_is_refused()
    {
        var types = Collections();
        var members = string.Concat(types.Select((type, i) => $"[Valid] public {Name(type)} M{i} {{ get; set; }}\n"));

        var built = RunWithWatchdog(() => Build(Line + "public sealed class Host {\n" + members + "}"));

        var named = built.Findings("APILITE042")
            .Select(found => Regex.Match(found.GetMessage(), "on '(M\\d+)'").Groups[1].Value)
            .Order(StringComparer.Ordinal).ToArray();
        Assert.True(types.Length > 10, $"only {types.Length} collection types were derived");
        Assert.Equal(Enumerable.Range(0, types.Length).Select(i => "M" + i).Order(StringComparer.Ordinal), named);
        Assert.DoesNotContain("__valid", built.Text, Ordinal);
    }

    private static Type[] Elements() => [.. typeof(object).Assembly.GetExportedTypes()
        .Where(type => !type.IsGenericTypeDefinition && !type.IsByRefLike && !type.IsNested && !type.IsPointer
            && !(type.IsAbstract && type.IsSealed) && type != typeof(void) && type.FullName is not null)
        .OrderBy(type => type.FullName, StringComparer.Ordinal)];

    [Fact(DisplayName = "[SEC][UC-025] an array and a list of every public type of the core library is refused as a "
                        + "[Valid] member, once each, with no cascade")]
    public void Every_core_library_element_type_is_refused()
    {
        var types = Elements();
        var members = string.Concat(types.SelectMany((type, i) => new[]
        {
            $"[Valid] public global::{type.FullName} [] A{i} {{ get; set; }}\n",
            $"[Valid] public List<global::{type.FullName}> L{i} {{ get; set; }}\n",
        }));

        // Some core types are for evaluation only: naming one is an error until it is allowed.
        var host = "#pragma warning disable SYSLIB5003\npublic sealed class Host {\n" + members + "}";
        var built = RunWithWatchdog(() => Build(host), TimeSpan.FromSeconds(120));

        var named = built.Findings("APILITE042")
            .Select(found => Regex.Match(found.GetMessage(), "on '([AL]\\d+)'").Groups[1].Value)
            .Order(StringComparer.Ordinal).ToArray();
        Assert.True(types.Length > 500, $"only {types.Length} element types were derived");
        Assert.Equal(
            Enumerable.Range(0, types.Length).SelectMany(i => new[] { "A" + i, "L" + i }).Order(StringComparer.Ordinal),
            named);
        Assert.DoesNotContain("__valid", built.Text, Ordinal);
    }
}
