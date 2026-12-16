using System.Text.Json;

namespace Neemle.ApiLite;

internal static class SchemaNameMerge
{
    private const string Reference = "\"$ref\":\"#/components/schemas/";

    internal static (string[] Paths, string[] Schemas) Apply(IReadOnlyList<ApiLiteModule> modules)
    {
        string[] paths = [.. modules.Select(m => m.OpenApiPaths)];
        string[] schemas = [.. modules.Select(m => m.OpenApiSchemas)];
        var read = Array.ConvertAll(schemas, Read);
        var entries = read
            .SelectMany((r, module) => (r ?? []).Select(s => (Module: module, s.Name, s.Value))).ToArray();
        var taken = entries.Select(e => e.Name).ToHashSet(StringComparer.Ordinal);
        if (taken.Count == entries.Length) return (paths, schemas);

        var classes = Classes(entries);
        var names = Names([.. entries.Select(e => e.Name)], classes, taken);
        var own = Enumerable.Range(0, entries.Length).ToLookup(i => entries[i].Module);
        var written = new HashSet<int>();
        for (var module = 0; module < read.Length; module++)
        {
            if (read[module] is null) continue;
            var renames = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var i in own[module].Where(i => names[classes[i]] != entries[i].Name))
                renames[entries[i].Name] = names[classes[i]];
            string Renamed(string name) => renames.GetValueOrDefault(name, name);
            schemas[module] = string.Join(",", own[module].Where(i => written.Add(classes[i]))
                .Select(i => PathItemMerge.Text(names[classes[i]]) + ":" + Rewritten(entries[i].Value, Renamed)));
            paths[module] = Rewritten(paths[module], Renamed);
        }

        return (paths, schemas);
    }

    private static List<(string Name, string Value)>? Read(string schemas)
    {
        try
        {
            using var document = PathItemMerge.Parsed(schemas);
            return [.. document.RootElement.EnumerateObject().Select(s => (s.Name, s.Value.GetRawText()))];
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    private static int[] Classes(IReadOnlyList<(int Module, string Name, string Value)> entries)
    {
        var classes = Grouped(entries.Select(e => (0, e.Name + "\u0001" + e.Value)));
        while (true)
        {
            var within = new Dictionary<(int Module, string Name), int>();
            for (var i = 0; i < entries.Count; i++) within[(entries[i].Module, entries[i].Name)] = classes[i];
            var split = Grouped(entries.Select((e, i) => (classes[i], Rewritten(
                e.Value, name => within.TryGetValue((e.Module, name), out var held) ? "\u0001" + held : name))));
            if (split.Max() == classes.Max()) return classes;
            classes = split;
        }
    }

    private static int[] Grouped(IEnumerable<(int Previous, string Text)> keys)
    {
        var ids = new Dictionary<(int Previous, string Text), int>();
        var grouped = new List<int>();
        foreach (var key in keys)
        {
            if (!ids.TryGetValue(key, out var id)) ids.Add(key, id = ids.Count);
            grouped.Add(id);
        }

        return [.. grouped];
    }

    private static string[] Names(string[] stated, int[] classes, HashSet<string> taken)
    {
        var given = new HashSet<string>(StringComparer.Ordinal);
        var names = new string[classes.Max() + 1];
        for (var i = 0; i < classes.Length; i++)
            names[classes[i]] ??= given.Add(stated[i]) ? stated[i] : Free(stated[i], taken);
        return names;
    }

    private static string Free(string name, HashSet<string> taken)
    {
        var number = 2;
        while (!taken.Add(name + "_" + number)) number++;
        return name + "_" + number;
    }

    private static string Rewritten(string text, Func<string, string> renamed)
    {
        var parts = text.Split(Reference);
        for (var i = 1; i < parts.Length; i++)
        {
            var name = parts[i].Split('"')[0];
            parts[i] = renamed(name) + parts[i][name.Length..];
        }

        return string.Join(Reference, parts);
    }
}
