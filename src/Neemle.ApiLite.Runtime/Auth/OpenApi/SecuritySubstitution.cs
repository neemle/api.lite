using System.Text;

namespace Neemle.ApiLite;

internal static class SecuritySubstitution
{
    internal static string Apply(string paths, IReadOnlyList<IAuthenticationProvider> providers)
    {
        if (providers.Count == 0) return paths;
        var source = Encoding.UTF8.GetBytes("{" + paths + "}");
        var marked = OperationSecurityReader.Read(source)
            .Where(o => IsMarker(Encoding.UTF8.GetString(source, o.Start, o.Length)))
            .ToArray();
        return marked.Length == 0
            ? paths
            : Splice(source, marked, Encoding.UTF8.GetBytes(RestSecurityJson.Alternatives(providers, [])));
    }

    private static bool IsMarker(string security) =>
        security is SecurityMarker.Sentinel or SecurityMarker.TransitionalBearerAlias;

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
