using System.Text.RegularExpressions;

namespace Neemle.ApiLite.Tests;

// What the generated json.lite codec writes for a type: the codec file registers the writer of a type by name,
// `JsonCodec<global::Wire.D>.Register(W_Wire_D_<hash>, R_Wire_D_<hash>)`, and the writer is the method of that name.
internal static class JsonLiteCodec
{
    // The text of the writer the codec registers for the type (written as in the generated text, for example
    // global::Wire.D), from the brace that opens its body to the brace that closes it; empty when the codec registers
    // none or the writer is not declared.
    internal static string WriterBody(string codec, string type)
    {
        var link = Regex.Match(codec, $@"JsonCodec<{Regex.Escape(type)}>\s*\.\s*Register\(\s*(?<writer>\w+)\s*,");
        var declared = link.Success ? Regex.Match(codec, $@"\bvoid\s+{link.Groups["writer"].Value}\s*\(") : Match.Empty;
        var open = declared.Success ? codec.IndexOf('{', declared.Index) : -1;
        if (open < 0) return "";
        for (int depth = 0, i = open; i < codec.Length; i++)
        {
            depth += codec[i] == '{' ? 1 : codec[i] == '}' ? -1 : 0;
            if (depth == 0) return codec[open..(i + 1)];
        }

        return "";
    }

    // The names the writer writes, ordered: the argument of every WritePropertyName call.
    internal static string[] Names(string body) =>
    [
        .. Regex.Matches(body, @"WritePropertyName\(\s*""(?<name>(?:[^""\\]|\\.)*)""\s*\)")
            .Select(m => m.Groups["name"].Value).Order(StringComparer.Ordinal),
    ];
}
