namespace Neemle.ApiLite.Tests;

// What the generated json.lite codec writes for a type. The codec file names the writer of a type where it registers
// it, `JsonCodec<global::Wire.D>.Register(W_Wire_D_<hash>, R_Wire_D_<hash>)`, so the writer of the type itself is found
// through that link and by its exact name, never by a prefix that another type's writer could share.
internal static class JsonLiteWriters
{
    // The code tokens of the body of the writer the codec registers for the type (written as in the generated text,
    // for example global::Wire.D); empty when the codec registers none or the registered name has no declaration.
    internal static List<CodeToken> Of(string codec, string type)
    {
        var code = GeneratedText.Code(codec);
        var link = $"global::Neemle.JsonLite.JsonCodec<{type}>.Register(";
        var at = GeneratedText.IndexOf(code, link);
        if (at < 0 || GeneratedText.IndexOf(code, link, at + 1) >= 0) return [];
        var name = code[at + GeneratedText.Code(link).Count];
        return name.Kind == CodeToken.Kinds.Word ? GeneratedText.Method(codec, name.Text, exact: true) : [];
    }

    // The member names the body writes: the string argument of every WritePropertyName call, whatever it is called on.
    internal static string[] Names(IReadOnlyList<CodeToken> body)
    {
        var names = new List<string>();
        for (var i = 0; i + 3 < body.Count; i++)
        {
            var call = body[i].Text == "WritePropertyName" && body[i + 1].Text == "(" && body[i + 3].Text == ")";
            if (call && body[i + 2].Kind == CodeToken.Kinds.String) names.Add(body[i + 2].Text.Trim('"'));
        }

        return [.. names.Order(StringComparer.Ordinal)];
    }
}
