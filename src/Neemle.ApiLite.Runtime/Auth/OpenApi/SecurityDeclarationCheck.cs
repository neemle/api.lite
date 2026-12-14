using System.Text;
using System.Text.Json;

namespace Neemle.ApiLite;

internal static class SecurityDeclarationCheck
{
    internal static IReadOnlyList<string> Refusals(string paths, IReadOnlyList<IAuthenticationProvider> providers)
    {
        var declared = providers.Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
        var source = Encoding.UTF8.GetBytes("{" + paths + "}");
        return
        [
            .. OperationSecurityReader.Read(source).SelectMany(o => Named(source.AsMemory(o.Start, o.Length))
                .Where(name => !declared.Contains(name))
                .Select(name => $"{o.Method} {o.Path} names the security scheme '{name}'")),
        ];
    }

    private static IReadOnlyList<string> Named(ReadOnlyMemory<byte> security)
    {
        using var document = JsonDocument.Parse(security);
        return [.. document.RootElement.EnumerateArray().SelectMany(r => r.EnumerateObject().Select(s => s.Name))];
    }
}
