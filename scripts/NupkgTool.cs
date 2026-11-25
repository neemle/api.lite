#:property EnableAotAnalyzer=false
#:property EnableTrimAnalyzer=false
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

if (args.Length < 2)
{
    Console.Error.WriteLine("usage: NupkgTool.cs entries <nupkg> | show <nupkg> <entry> | compare <nupkgA> <nupkgB>");
    return 2;
}

static SortedDictionary<string, string> Entries(string nupkg)
{
    var map = new SortedDictionary<string, string>(StringComparer.Ordinal);
    using var zip = ZipFile.OpenRead(nupkg);
    foreach (var e in zip.Entries)
    {
        if (e.FullName.EndsWith('/') || e.FullName is "[Content_Types].xml" or "_rels/.rels" || e.FullName.StartsWith("package/services/", StringComparison.Ordinal))
            continue;
        if (e.FullName.EndsWith(".nuspec", StringComparison.Ordinal)) continue;
        using var s = e.Open();
        map[e.FullName] = Convert.ToHexString(SHA256.HashData(s)).ToLowerInvariant();
    }
    return map;
}

switch (args[0])
{
    case "strip":
    {
        using var source = ZipFile.OpenRead(args[1]);
        if (File.Exists(args[2])) File.Delete(args[2]);
        using var target = ZipFile.Open(args[2], ZipArchiveMode.Create);
        var dropped = 0;
        foreach (var e in source.Entries)
        {
            if (e.FullName == args[3]) { dropped++; continue; }
            var copy = target.CreateEntry(e.FullName);
            using var from = e.Open();
            using var to = copy.Open();
            from.CopyTo(to);
        }
        if (dropped != 1) { Console.Error.WriteLine("entry not found: " + args[3]); return 1; }
        return 0;
    }
    case "sha512":
        Console.WriteLine(Convert.ToBase64String(SHA512.HashData(File.ReadAllBytes(args[1]))));
        return 0;
    case "entries":
        foreach (var (name, hash) in Entries(args[1])) Console.WriteLine(hash + "\t" + name);
        return 0;
    case "show":
    {
        using var zip = ZipFile.OpenRead(args[1]);
        var entry = zip.GetEntry(args[2]);
        if (entry is null) { Console.Error.WriteLine("no such entry: " + args[2]); return 1; }
        using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
        Console.Write(reader.ReadToEnd());
        return 0;
    }
    case "nuspec":
    {
        using var zip = ZipFile.OpenRead(args[1]);
        var entry = zip.Entries.FirstOrDefault(e => e.FullName.EndsWith(".nuspec", StringComparison.Ordinal));
        if (entry is null) { Console.Error.WriteLine("no nuspec"); return 1; }
        using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
        Console.Write(reader.ReadToEnd());
        return 0;
    }
    case "compare":
    {
        var a = Entries(args[1]);
        var b = Entries(args[2]);
        var differences = 0;
        foreach (var name in a.Keys.Union(b.Keys).Order(StringComparer.Ordinal))
        {
            var inA = a.TryGetValue(name, out var ha);
            var inB = b.TryGetValue(name, out var hb);
            if (inA && inB && ha == hb) continue;
            differences++;
            Console.WriteLine(!inA ? "ONLY-IN-SECOND\t" + name : !inB ? "ONLY-IN-FIRST\t" + name : "DIFFERENT\t" + name);
        }
        return differences == 0 ? 0 : 1;
    }
    default:
        Console.Error.WriteLine("unknown command " + args[0]);
        return 2;
}
