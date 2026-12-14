using System.Text.Json;

namespace Neemle.ApiLite;

internal static class OperationSecurityReader
{
    private const int PathDepth = 1;
    private const int MethodDepth = 2;
    private const int MemberDepth = 3;

    private static readonly HashSet<string> Methods =
        new(["get", "put", "post", "delete", "options", "head", "patch", "trace"], StringComparer.Ordinal);

    internal static IReadOnlyList<OperationSecurity> Read(ReadOnlySpan<byte> pathsObject)
    {
        var found = new List<OperationSecurity>();
        var reader = new Utf8JsonReader(pathsObject, new JsonReaderOptions { MaxDepth = int.MaxValue });
        var path = "";
        var method = "";
        while (reader.Read())
        {
            if (reader.TokenType != JsonTokenType.PropertyName) continue;
            if (reader.CurrentDepth == PathDepth) (path, method) = (reader.GetString()!, "");
            else if (reader.CurrentDepth == MethodDepth) method = reader.GetString()!;
            else if (reader.CurrentDepth == MemberDepth && IsOperation(path, method)
                     && reader.ValueTextEquals("security"u8))
                found.Add(Value(ref reader, path, method));
        }

        return found;
    }

    private static bool IsOperation(string path, string method) =>
        Methods.Contains(method) && !path.StartsWith("x-", StringComparison.Ordinal);

    private static OperationSecurity Value(ref Utf8JsonReader reader, string path, string method)
    {
        reader.Read();
        var start = (int)reader.TokenStartIndex;
        reader.Skip();
        return new OperationSecurity(path, method, start, (int)reader.BytesConsumed - start);
    }
}
