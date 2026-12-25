using System.Text;

namespace Neemle.ApiLite;

internal static class SecuritySubstitution
{
    // A marked action is served the REST providers as alternatives, in list order; one restricted to a list only those
    // the list names. With none of them on REST the marker stays, and SecurityDeclarationCheck refuses it at start-up.
    internal static string Apply(string paths, IReadOnlyList<IAuthenticationProvider> providers) =>
        providers.Count == 0 ? paths : Replace(paths, list => Served(providers, list));

    // requirements answers the security value of one marked operation from its list (null: the plain marker), or null
    // to leave the marker as it is.
    internal static string Replace(string paths, Func<string?, string?> requirements)
    {
        if (!paths.Contains(SecurityMarker.SchemeName, StringComparison.Ordinal)) return paths;
        var source = Encoding.UTF8.GetBytes("{" + paths + "}");
        // Operations of one marker value are served the same bytes: they are written once.
        var written = new Dictionary<string, byte[]?>(StringComparer.Ordinal);
        byte[]? Bytes(string value)
        {
            if (written.TryGetValue(value, out var cached)) return cached;
            var bytes = Written(value, requirements) is { } text ? Encoding.UTF8.GetBytes(text) : null;
            written.Add(value, bytes);
            return bytes;
        }

        var marked = OperationSecurityReader.Read(source)
            .Select(o => (Operation: o, Written: Bytes(Encoding.UTF8.GetString(source, o.Start, o.Length))))
            .Where(x => x.Written is not null)
            .Select(x => (x.Operation, Written: x.Written!))
            .ToArray();
        return marked.Length == 0 ? paths : Splice(source, marked);
    }

    private static string? Served(IReadOnlyList<IAuthenticationProvider> providers, string? list)
    {
        IAuthenticationProvider[] listed = [.. providers.Where(p => list is null || SchemeList.Permits(list, p.Name))];
        return list is null || listed.Length == 0
            ? RestSecurityJson.Alternatives(listed, [])
            : "[{" + string.Join(",", listed.Select(p => "\"" + p.Name + "\":[]")) + "}]";
    }

    private static string? Written(string value, Func<string?, string?> requirements)
    {
        if (value == SecurityMarker.Sentinel) return requirements(null);
        return value.StartsWith(SecurityMarker.ListPrefix, StringComparison.Ordinal)
            && value.EndsWith(SecurityMarker.ListSuffix, StringComparison.Ordinal)
                ? requirements(value[SecurityMarker.ListPrefix.Length..^SecurityMarker.ListSuffix.Length])
                : null;
    }

    private static string Splice(byte[] source, IReadOnlyList<(OperationSecurity Operation, byte[] Written)> marked)
    {
        using var output = new MemoryStream();
        var at = 1;
        foreach (var (operation, written) in marked)
        {
            output.Write(source, at, operation.Start - at);
            output.Write(written);
            at = operation.Start + operation.Length;
        }

        output.Write(source, at, source.Length - 1 - at);
        return Encoding.UTF8.GetString(output.ToArray());
    }
}
