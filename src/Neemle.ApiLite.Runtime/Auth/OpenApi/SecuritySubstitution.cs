using System.Text;

namespace Neemle.ApiLite;

internal static class SecuritySubstitution
{
    internal static string Apply(string paths, IReadOnlyList<IAuthenticationProvider> providers) =>
        providers.Count == 0 ? paths : Replace(paths, RestSecurityJson.Alternatives(providers, []));

    internal static string Replace(string paths, string requirements)
    {
        if (!paths.Contains(SecurityMarker.SchemeName, StringComparison.Ordinal)) return paths;
        var source = Encoding.UTF8.GetBytes("{" + paths + "}");
        var marked = OperationSecurityReader.Read(source)
            .Where(o => Encoding.UTF8.GetString(source, o.Start, o.Length) == SecurityMarker.Sentinel)
            .ToArray();
        return marked.Length == 0 ? paths : Splice(source, marked, Encoding.UTF8.GetBytes(requirements));
    }

    private static string Splice(byte[] source, IReadOnlyList<OperationSecurity> marked, byte[] replacement)
    {
        using var output = new MemoryStream();
        var at = 1;
        foreach (var operation in marked)
        {
            output.Write(source, at, operation.Start - at);
            output.Write(replacement);
            at = operation.Start + operation.Length;
        }

        output.Write(source, at, source.Length - 1 - at);
        return Encoding.UTF8.GetString(output.ToArray());
    }
}
