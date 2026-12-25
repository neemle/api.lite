using System.Buffers;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Neemle.ApiLite;

public static class ValidationFormats
{
    private const int MaxEmailOctets = 254;
    private const int MaxLocalOctets = 64;
    private const int MaxUrlLength = 2048;
    private const int MaxHostLength = 253;
    private const int MaxLabelLength = 63;
    private const string AtomSymbols = "!#$%&'*+-/=?^_`{|}~";
    private const string SchemeEnd = "://";

    public static bool IsEmail(string? value)
    {
        if (value is null || value.Length > MaxEmailOctets) return false;
        if (Encoding.UTF8.GetByteCount(value) > MaxEmailOctets) return false;

        var at = value.IndexOf('@');
        if (at < 0 || at != value.LastIndexOf('@')) return false;

        return IsLocalPart(value.AsSpan(0, at)) && IsEmailDomain(value.AsSpan(at + 1));
    }

    public static bool IsUrl(string? value)
    {
        if (value is null || value.Length > MaxUrlLength || !AllRunes(value, IsUrlRune)) return false;

        var colon = value.IndexOf(SchemeEnd, StringComparison.Ordinal);
        if (colon < 0 || !IsWebScheme(value.AsSpan(0, colon))) return false;

        var rest = value[(colon + SchemeEnd.Length)..];
        var end = rest.AsSpan().IndexOfAny('/', '?', '#');
        return IsAuthority(end < 0 ? rest : rest[..end]);
    }

    private static bool IsWebScheme(ReadOnlySpan<char> scheme) =>
        Ascii.EqualsIgnoreCase(scheme, "http") || Ascii.EqualsIgnoreCase(scheme, "https");

    private static bool IsLocalPart(ReadOnlySpan<char> local)
    {
        if (Encoding.UTF8.GetByteCount(local) > MaxLocalOctets) return false;

        foreach (var atom in local.Split('.'))
            if (local[atom].IsEmpty || !AllRunes(local[atom], IsAtomRune)) return false;

        return true;
    }

    private static bool IsEmailDomain(ReadOnlySpan<char> domain) =>
        domain.Contains('.') && !IsNumber(LastLabel(domain)) && AllLabels(domain);

    private static ReadOnlySpan<char> LastLabel(ReadOnlySpan<char> host) => host[(host.LastIndexOf('.') + 1)..];

    private static bool AllLabels(ReadOnlySpan<char> host)
    {
        foreach (var label in host.Split('.'))
            if (!IsLabel(host[label])) return false;

        return true;
    }

    private static bool IsAuthority(string authority)
    {
        if (authority.StartsWith('['))
        {
            var close = authority.IndexOf(']');
            return close > 0 && IsIPv6(authority[1..close]) && IsPortSuffix(authority[(close + 1)..]);
        }

        var colon = authority.IndexOf(':');
        return colon < 0 ? IsHost(authority) : IsHost(authority.AsSpan(0, colon)) && IsPortSuffix(authority[colon..]);
    }

    private static bool IsPortSuffix(string suffix) =>
        suffix.Length == 0
        || (suffix[0] == ':'
            && ushort.TryParse(suffix.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var port)
            && port > 0);

    private static bool IsIPv6(string literal) =>
        AllRunes(literal, rune => rune.Value is ':' or '.' || (rune.IsAscii && char.IsAsciiHexDigit((char)rune.Value)))
        && IPAddress.TryParse(literal, out var address)
        && address.AddressFamily == AddressFamily.InterNetworkV6;

    private static bool IsHost(ReadOnlySpan<char> host)
    {
        if (host.Length > MaxHostLength) return false;

        return IsNumber(LastLabel(host)) ? IsIPv4(host) : AllLabels(host);
    }

    private static bool IsIPv4(ReadOnlySpan<char> host)
    {
        var parts = 0;
        foreach (var part in host.Split('.'))
        {
            if (!IsOctet(host[part])) return false;
            parts++;
        }

        return parts == 4;
    }

    private static bool IsOctet(ReadOnlySpan<char> part) =>
        byte.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out _)
        && (part.Length == 1 || part[0] != '0');

    private static bool IsNumber(ReadOnlySpan<char> label) => !label.IsEmpty && AllRunes(label, Rune.IsDigit);

    private static bool IsLabel(ReadOnlySpan<char> label)
    {
        if (label.Length == 0 || label[0] == '-' || label[^1] == '-') return false;
        if (!AllRunes(label, IsLabelRune)) return false;

        Rune.DecodeFromUtf16(label, out var first, out _);
        return !IsMark(first) && CodePoints(label) <= MaxLabelLength;
    }

    private static int CodePoints(ReadOnlySpan<char> text)
    {
        var count = 0;
        foreach (var _ in text.EnumerateRunes()) count++;
        return count;
    }

    private static bool AllRunes(ReadOnlySpan<char> text, Func<Rune, bool> allowed)
    {
        while (!text.IsEmpty)
        {
            if (Rune.DecodeFromUtf16(text, out var rune, out var used) != OperationStatus.Done) return false;
            if (!allowed(rune)) return false;
            text = text[used..];
        }

        return true;
    }

    private static bool IsJoiner(Rune rune) => rune.Value is 0x200C or 0x200D;

    private static bool IsMark(Rune rune) => Rune.GetUnicodeCategory(rune)
        is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark;

    private static bool IsLabelRune(Rune rune) =>
        Rune.IsLetter(rune) || IsMark(rune) || Rune.IsDigit(rune) || IsJoiner(rune) || rune.Value is '-' or 0x00B7;

    private static bool IsAtomRune(Rune rune)
    {
        if (rune.IsAscii) return Rune.IsLetterOrDigit(rune) || AtomSymbols.Contains((char)rune.Value);

        return IsJoiner(rune) || Rune.GetUnicodeCategory(rune)
            is not (UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.PrivateUse
                or UnicodeCategory.OtherNotAssigned or UnicodeCategory.SpaceSeparator
                or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator);
    }

    private static bool IsUrlRune(Rune rune) =>
        !Rune.IsWhiteSpace(rune) && !Rune.IsControl(rune)
        && (IsJoiner(rune) || Rune.GetUnicodeCategory(rune) != UnicodeCategory.Format)
        && rune.Value is not ('\\' or '<' or '>' or '"');
}
