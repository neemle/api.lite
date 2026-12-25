using Xunit;

namespace Neemle.ApiLite.Tests;

public static class CharsetRows
{
    internal static readonly string[] Names = ["utf-8", "utf-16", "iso-8859-1"];

    public static TheoryData<string> Declared()
    {
        var rows = new TheoryData<string>();
        foreach (var name in Names) rows.Add(name);
        return rows;
    }

    public static TheoryData<string, byte[]> Undecodable() => new()
    {
        { "us-ascii", [0x22, 0xC3, 0xA9, 0x22] },
        { "utf-16", [0x22, 0x00, 0x00, 0xD8, 0x22, 0x00] },
    };

    internal static string Json(string charset) => "application/json; charset=" + charset;
}
