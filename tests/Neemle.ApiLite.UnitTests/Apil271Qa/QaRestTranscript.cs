using System.Text;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-271 QA (throwaway) AC2/AC4: what REST answers over a request, written out so base and head can be diffed.
public sealed class QaRestTranscript
{
    private static readonly string?[] ContentTypes =
    [
        "application/json; charset=utf-8", "application/json; charset=utf8", "application/json; charset=\"utf-8\"",
        "application/json; charset=utf-16", "application/json; charset=\"utf-16\"", "application/json; charset=bogus",
        "application/json; charset=us-ascii", "application/json; charset=iso-8859-1", "application/problem+json",
        "text/plain", "garbage", null,
    ];

    [Fact]
    public async Task Transcript()
    {
        var into = Path.Combine(LibraryTree.Root, ".dev-temp", "qa");
        Directory.CreateDirectory(into);
        var lines = new StringBuilder();
        var summary = new StringBuilder();
        foreach (var shape in QaBodies.Shapes)
        foreach (var stj in new[] { false, true })
        foreach (var list in new[] { false, true })
        {
            var tag = shape.Name + "|" + (stj ? "stj" : "lite") + "|" + (list ? "list" : "first");
            QaBodies.Built built;
            try
            {
                built = QaBodies.Build(shape, list, stj, null);
            }
            catch (Exception failure)
            {
                summary.AppendLine(tag + " UNBUILT " + QaBodies.Stable(failure.Message.ReplaceLineEndings(" ")));
                continue;
            }

            var corpus = QaBodies.Corpus(shape);
            var kinds = new SortedDictionary<string, int>(StringComparer.Ordinal);
            void Line(int index, string? type, string answer)
            {
                var kind = answer.Split(':', ' ')[0];
                kinds[kind] = kinds.GetValueOrDefault(kind) + 1;
                lines.Append(tag).Append('|').Append(type).Append('|').Append(index).Append('|')
                    .AppendLine(answer.Replace("\r", "\\r").Replace("\n", "\\n"));
            }

            for (var i = 0; i < corpus.Count; i++)
                Line(i, "application/json", await QaBodies.OverRest(built, corpus[i], "application/json"));

            var seed = Encoding.UTF8.GetBytes(shape.Seeds[0]);
            byte[][] subset =
            [
                seed, [0xEF, 0xBB, 0xBF, .. seed], Encoding.Unicode.GetBytes(shape.Seeds[0]),
                [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(shape.Seeds[0])], "{}"u8.ToArray(),
                "null"u8.ToArray(), "{"u8.ToArray(), [], [0xC3, 0x28], "{\"name\":\"é\"}"u8.ToArray(),
            ];
            for (var t = 0; t < ContentTypes.Length; t++)
            for (var i = 0; i < subset.Length; i++)
                Line(i, ContentTypes[t], await QaBodies.OverRest(built, subset[i], ContentTypes[t]));

            summary.AppendLine(tag + " inputs=" + corpus.Count + " " + string.Join(" ", kinds.Select(k => k.Key + "=" + k.Value)));
        }

        File.WriteAllText(Path.Combine(into, "transcript.txt"), lines.ToString());
        File.WriteAllText(Path.Combine(into, "transcript-summary.txt"), summary.ToString());
    }
}
