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
        var marked = OperationSecurityReader.Read(source)
            .Select(o => (
                Operation: o,
                Written: Written(Encoding.UTF8.GetString(source, o.Start, o.Length), requirements)))
            .Where(x => x.Written is not null)
            .Select(x => (x.Operation, Written: Encoding.UTF8.GetBytes(x.Written!)))
            .ToArray();
        return marked.Length == 0 ? paths : Splice(source, marked);
    }

    private static string? Served(IReadOnlyList<IAuthenticationProvider> providers, string? list)
    {
        IAuthenticationProvider[] listed = [.. providers.Where(p => list is null || SchemeList.Permits(list, p.Name))];
        return listed.Length == 0 ? null : RestSecurityJson.Alternatives(listed, []);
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
