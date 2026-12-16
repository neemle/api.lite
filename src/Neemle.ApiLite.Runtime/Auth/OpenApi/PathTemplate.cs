using System.Text;

namespace Neemle.ApiLite;

internal static class PathTemplate
{
    internal static string Shape(string key) => key.StartsWith('/') && key.Contains('{') ? Read(key, []) : key;

    internal static IReadOnlyList<string> Names(string key)
    {
        var names = new List<string>();
        Read(key, names);
        return names;
    }

    private static string Read(string key, List<string> names)
    {
        var shape = new StringBuilder();
        var i = 0;
        while (i < key.Length)
        {
            var end = Closing(key, i);
            if (end > i)
            {
                names.Add(key[(i + 1)..end]);
                shape.Append("{}");
                i = end + 1;
                continue;
            }

            var length = Doubled(key, i) ? 2 : 1;
            shape.Append(key, i, length);
            i += length;
        }

        return shape.ToString();
    }

    private static int Closing(string key, int open)
    {
        if (key[open] != '{' || Doubled(key, open)) return -1;
        var next = key.AsSpan(open + 1).IndexOfAny('{', '}');
        var end = next < 0 ? -1 : open + 1 + next;
        return end > open + 1 && key[end] == '}' ? end : -1;
    }

    private static bool Doubled(string key, int i) =>
        i + 1 < key.Length && (key[i] == '{' || key[i] == '}') && key[i + 1] == key[i];
}
