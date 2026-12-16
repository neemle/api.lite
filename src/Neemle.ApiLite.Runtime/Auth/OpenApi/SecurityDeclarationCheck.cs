using System.Text;
using System.Text.Json;

namespace Neemle.ApiLite;

internal static class SecurityDeclarationCheck
{
    private const string Undeclared = "names security schemes that no REST provider declares:";
    private const string Misshapen = "holds security values that are not arrays of security requirement objects:";

    internal static void Require(string paths, IReadOnlyList<IAuthenticationProvider> providers)
    {
        var declared = providers.Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
        var source = Encoding.UTF8.GetBytes("{" + paths + "}");
        var operations = OperationSecurityReader.Read(source)
            .Select(o => (At: o.Method + " " + o.Path, Names: Named(source.AsMemory(o.Start, o.Length))))
            .ToArray();
        Refuse(Misshapen, [.. operations.Where(o => o.Names is null).Select(o => o.At)]);
        Refuse(Undeclared,
        [
            .. operations.SelectMany(o => o.Names!
                .Where(name => !declared.Contains(name))
                .Select(name => $"{o.At} names the security scheme '{name}'")),
        ]);
    }

    private static void Refuse(string reason, IReadOnlyList<string> lines)
    {
        if (lines.Count > 0)
            throw new InvalidOperationException(
                "Neemle.ApiLite: the OpenAPI document " + reason + "\n"
                + string.Join("\n", lines.Select(l => "- " + l)));
    }

    private static IReadOnlyList<string>? Named(ReadOnlyMemory<byte> security)
    {
        using var document = JsonDocument.Parse(security, new JsonDocumentOptions { MaxDepth = int.MaxValue });
        var value = document.RootElement;
        if (value.ValueKind != JsonValueKind.Array
            || value.EnumerateArray().Any(r => r.ValueKind != JsonValueKind.Object)) return null;
        return [.. value.EnumerateArray().SelectMany(r => r.EnumerateObject().Select(s => s.Name))];
    }
}
