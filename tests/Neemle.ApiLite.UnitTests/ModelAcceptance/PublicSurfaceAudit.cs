using System.Reflection;

namespace Neemle.ApiLite.Tests;

internal static class PublicSurfaceAudit
{
    private const int Depth = 4;

    private const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance
        | BindingFlags.Static | BindingFlags.DeclaredOnly;

    internal static string[] Findings(Assembly assembly) =>
        Findings(assembly.GetExportedTypes(), CustomAttributeData.GetCustomAttributes(assembly));

    internal static string[] Findings(IEnumerable<Type> types, IEnumerable<CustomAttributeData>? assembly = null) =>
        [.. (assembly ?? []).SelectMany(data => Attribute("assembly", data))
            .Concat(types.SelectMany(Names))
            .SelectMany(entry => VocabularyAudit.InText(entry.Text).Select(hit => Report(entry, hit)))
            .Distinct(StringComparer.Ordinal)];

    internal static IEnumerable<(string Where, string Text)> Names(Type type)
    {
        var name = type.FullName ?? type.Name;
        yield return (name, name);
        foreach (var argument in type.IsGenericTypeDefinition ? type.GetGenericArguments() : [])
            yield return (name, argument.Name);
        foreach (var data in CustomAttributeData.GetCustomAttributes(type))
            foreach (var entry in Attribute(name, data)) yield return entry;
        foreach (var member in type.GetMembers(Declared).Where(m => m is not Type && Visible(m)))
            foreach (var entry in Member(name, member)) yield return entry;
    }

    internal static IEnumerable<(string Where, string Text)> Attribute(string where, CustomAttributeData data)
    {
        var site = where + "[" + data.AttributeType.Name + "]";
        yield return (site, data.AttributeType.FullName ?? data.AttributeType.Name);
        foreach (var text in data.ConstructorArguments.SelectMany(a => Values(a, Depth))) yield return (site, text);
        foreach (var named in data.NamedArguments)
        {
            yield return (site, named.MemberName);
            foreach (var text in Values(named.TypedValue, Depth)) yield return (site, text);
        }
    }

    private static string Report((string Where, string Text) entry, string hit) =>
        entry.Where + " '" + entry.Text + "' " + hit;

    private static IEnumerable<(string Where, string Text)> Member(string owner, MemberInfo member)
    {
        var where = owner + "." + member.Name;
        yield return (where, member.Name);
        foreach (var data in CustomAttributeData.GetCustomAttributes(member))
            foreach (var entry in Attribute(where, data)) yield return entry;
        if (member is FieldInfo { IsLiteral: true } field && field.GetRawConstantValue() is string text)
            yield return (where, text);
        foreach (var entry in member is MethodBase method ? Parameters(where, method) : [])
            yield return entry;
    }

    private static IEnumerable<(string Where, string Text)> Parameters(string where, MethodBase method)
    {
        foreach (var argument in method.IsGenericMethodDefinition ? method.GetGenericArguments() : [])
            yield return (where, argument.Name);
        foreach (var parameter in method.GetParameters())
        {
            var site = where + "(" + parameter.Name + ")";
            yield return (site, parameter.Name ?? "");
            foreach (var data in CustomAttributeData.GetCustomAttributes(parameter))
                foreach (var entry in Attribute(site, data)) yield return entry;
        }
    }

    private static IEnumerable<string> Values(CustomAttributeTypedArgument argument, int depth)
    {
        if (depth == 0) yield break;
        switch (argument.Value)
        {
            case string text: yield return text; break;
            case Type type: yield return type.FullName ?? type.Name; break;
            case IEnumerable<CustomAttributeTypedArgument> items:
                foreach (var text in items.SelectMany(item => Values(item, depth - 1))) yield return text;
                break;
            case not null when argument.ArgumentType.IsEnum:
                yield return Enum.GetName(argument.ArgumentType, argument.Value) ?? "";
                break;
        }
    }

    private static bool Visible(MemberInfo member) => member switch
    {
        MethodBase method => method.IsPublic || method.IsFamily || method.IsFamilyOrAssembly,
        FieldInfo field => field.IsPublic || field.IsFamily || field.IsFamilyOrAssembly,
        PropertyInfo property => (property.GetMethod ?? property.SetMethod) is { } accessor && Visible(accessor),
        EventInfo changed => changed.AddMethod is { } add && Visible(add),
        _ => false,
    };
}
