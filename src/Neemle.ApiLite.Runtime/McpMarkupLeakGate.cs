using System.Text.Json;

namespace Neemle.ApiLite;

public static class McpMarkupLeakGate
{
    public const string HarnessNamespace = "antml:";

    public static readonly IReadOnlyList<string> WrapperElements = ["parameter", "invoke", "function_calls"];

    public static string? Validate(
        string toolName, IReadOnlyCollection<string> declared, JsonElement args, Func<string, bool> isProseArgument)
    {
        if (args.ValueKind != JsonValueKind.Object) return null;

        List<string>? offending = null;
        foreach (var prop in args.EnumerateObject())
        {
            if (prop.Value.ValueKind != JsonValueKind.String) continue;
            if (!isProseArgument(prop.Name)) continue;
            if (prop.Value.GetString() is not { } value) continue;
            if (Scan(value, declared) is not { } token) continue;
            var spelt = $"'{prop.Name}' carries `{token}` outside any code span or fence";
            (offending ??= []).Add(spelt);
        }

        return offending is null ? null : Refusal(toolName, offending);
    }

    public static string? Validate(
        string toolName, IReadOnlyCollection<string> declared, McpArguments args, Func<string, bool> isProseArgument) =>
        Validate(toolName, declared, args.Json, isProseArgument);

    public static string Refusal(string toolName, IReadOnlyList<string> offending)
    {
        var plural = offending.Count == 1 ? "argument" : "arguments";
        return $"Leaked tool-call markup in the body {plural} of tool '{toolName}': "
             + $"{McpArgumentValidation.Capped(offending)}. That is the signature of a tool call captured as "
             + "TEXT instead of parsed — the tail of the call, closing the argument you were writing — and "
             + "storing it corrupts the body: it renders to every later reader, and it defeats the "
             + "read-modify-write procedure that appends to these fields, because the original can no longer "
             + "be established as a byte-exact prefix. The whole call was refused and nothing was written. "
             + "IF YOU MEANT TO QUOTE THIS MARKUP — to report this very defect, which is a thing this server "
             + "must let you do — put it in an inline code span or a fenced code block and send it again. "
             + "The same characters are ACCEPTED there. This server cannot tell a leak from a quotation by "
             + "reading the characters, because they are the same characters; the fence is the only signal "
             + "there is, so it is the one asked for. Nothing else in the body needs to change.";
    }

    public static string? Scan(string value, IReadOnlyCollection<string> declared)
    {
        if (value.IndexOf('<') < 0) return null;
        var quoted = QuotationMask(value);

        foreach (var element in WrapperElements)
        {
            foreach (var prefix in Prefixes)
            {
                if (FirstUnquoted(value, quoted, "<" + prefix + element + ">") >= 0)
                    return "<" + prefix + element + ">";
                if (FirstUnquoted(value, quoted, "<" + prefix + element + " ") >= 0)
                    return "<" + prefix + element + " …>";
                if (FirstUnquoted(value, quoted, "</" + prefix + element + ">") >= 0)
                    return "</" + prefix + element + ">";
            }
        }

        foreach (var name in declared)
        {
            foreach (var prefix in Prefixes)
            {
                var close = "</" + prefix + name + ">";
                var open = "<" + prefix + name;
                var at = FirstUnquoted(value, quoted, close);
                while (at >= 0)
                {
                    if (!OpenedBefore(value, quoted, open, at)) return close;
                    at = FirstUnquoted(value, quoted, close, at + 1);
                }
            }
        }

        return null;
    }

    private static readonly string[] Prefixes = ["", HarnessNamespace];

    private static int FirstUnquoted(string value, bool[] quoted, string token, int from = 0)
    {
        if (from >= value.Length) return -1;
        var at = value.IndexOf(token, from, StringComparison.Ordinal);
        while (at >= 0)
        {
            if (!quoted[at]) return at;
            at = value.IndexOf(token, at + 1, StringComparison.Ordinal);
        }
        return -1;
    }

    private static bool OpenedBefore(string value, bool[] quoted, string open, int before)
    {
        var at = value.IndexOf(open, StringComparison.Ordinal);
        while (at >= 0 && at < before)
        {
            if (!quoted[at])
            {
                var next = at + open.Length < value.Length ? value[at + open.Length] : '\0';
                if (next is '>' or ' ' or '\t' or '\n' or '\r' or '/') return true;
            }
            at = value.IndexOf(open, at + 1, StringComparison.Ordinal);
        }
        return false;
    }

    public static bool[] QuotationMask(string text)
    {
        var mask = new bool[text.Length];
        MaskFences(text, mask);
        MaskCodeSpans(text, mask);
        return mask;
    }

    private static void MaskFences(string text, bool[] mask)
    {
        var open = false;
        var fenceChar = '\0';
        var line = 0;
        while (line < text.Length)
        {
            var end = text.IndexOf('\n', line);
            if (end < 0) end = text.Length;

            var run = FenceRun(text, line, end, out var runChar);
            if (run >= 3 && (!open || runChar == fenceChar))
            {
                if (!open) { open = true; fenceChar = runChar; }
                else open = false;
                for (var i = line; i < end; i++) mask[i] = true;
            }
            else if (open)
            {
                for (var i = line; i < end; i++) mask[i] = true;
            }

            line = end + 1;
        }
    }

    private static int FenceRun(string text, int from, int to, out char fenceChar)
    {
        fenceChar = '\0';
        var i = from;
        var indent = 0;
        while (i < to && text[i] == ' ' && indent < 4) { i++; indent++; }
        if (indent > 3 || i >= to) return 0;
        var c = text[i];
        if (c != '`' && c != '~') return 0;
        var run = 0;
        while (i < to && text[i] == c) { i++; run++; }
        fenceChar = c;
        return run;
    }

    private static void MaskCodeSpans(string text, bool[] mask)
    {
        var i = 0;
        while (i < text.Length)
        {
            if (text[i] != '`') { i++; continue; }
            var openStart = i;
            var openRun = 0;
            while (i < text.Length && text[i] == '`') { i++; openRun++; }
            if (mask[openStart]) continue;

            var j = i;
            var closed = -1;
            while (j < text.Length)
            {
                if (text[j] != '`') { j++; continue; }
                var closeRun = 0;
                while (j < text.Length && text[j] == '`') { j++; closeRun++; }
                if (closeRun == openRun) { closed = j; break; }
            }

            if (closed < 0) continue;
            for (var k = openStart; k < closed; k++) mask[k] = true;
            i = closed;
        }
    }
}
