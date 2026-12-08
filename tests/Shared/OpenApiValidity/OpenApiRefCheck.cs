using System.Globalization;
using System.Text.Json;

namespace Neemle.ApiLite.Tests.OpenApiValidity;

public static class OpenApiRefCheck
{
    public static void Run(JsonElement root, List<OpenApiFinding> findings) =>
        Walk(root, root, OpenApiJsonPath.Root, findings);

    private static void Walk(JsonElement node, JsonElement root, string path, List<OpenApiFinding> findings)
    {
        if (node.ValueKind == JsonValueKind.Array)
        {
            var index = 0;
            foreach (var item in node.EnumerateArray())
                Walk(item, root, OpenApiJsonPath.Index(path, index++), findings);
            return;
        }
        if (node.ValueKind != JsonValueKind.Object) return;
        foreach (var member in node.EnumerateObject())
        {
            var memberPath = OpenApiJsonPath.Member(path, member.Name);
            if (member.Name == "$ref" && member.Value.ValueKind == JsonValueKind.String)
                Check(member.Value.GetString()!, root, memberPath, findings);
            else
                Walk(member.Value, root, memberPath, findings);
        }
    }

    private static void Check(string reference, JsonElement root, string path, List<OpenApiFinding> findings)
    {
        if (!Resolves(root, reference))
            findings.Add(new(OpenApiRules.UnresolvedRef, path,
                "the reference '" + reference + "' does not resolve to a member of this document"));
    }

    private static bool Resolves(JsonElement root, string reference)
    {
        if (!reference.StartsWith('#')) return false;
        var pointer = Uri.UnescapeDataString(reference[1..]);
        if (pointer.Length == 0) return true;
        if (pointer[0] != '/') return false;
        var node = root;
        foreach (var raw in pointer[1..].Split('/'))
            if (!Step(node, raw.Replace("~1", "/").Replace("~0", "~"), out node)) return false;
        return true;
    }

    private static bool Step(JsonElement node, string token, out JsonElement next)
    {
        next = default;
        if (node.ValueKind == JsonValueKind.Object) return node.TryGetProperty(token, out next);
        if (node.ValueKind != JsonValueKind.Array
            || !int.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out var index)
            || index.ToString(CultureInfo.InvariantCulture) != token || index >= node.GetArrayLength())
            return false;
        next = node[index];
        return true;
    }
}
