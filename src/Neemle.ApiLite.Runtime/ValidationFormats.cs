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
    private static readonly string[] Schemes = ["http://", "https://"];

    public static bool IsEmail(string? value)
    {
        if (value is null || value.Length > MaxEmailOctets) return false;
        if (Encoding.UTF8.GetByteCount(value) > MaxEmailOctets) return false;

        var parts = value.Split('@');
        return parts.Length == 2 && IsLocalPart(parts[0]) && IsEmailDomain(parts[1]);
    }

    public static bool IsUrl(string? value)
    {
        if (value is null || value.Length > MaxUrlLength || !AllRunes(value, IsUrlRune)) return false;

        var scheme = SchemeLength(value);
        if (scheme == 0) return false;

        var rest = value[scheme..];
        var end = rest.AsSpan().IndexOfAny('/', '?', '#');
        return IsAuthority(end < 0 ? rest : rest[..end]);
    }

    private static int SchemeLength(string value)
    {
        foreach (var scheme in Schemes)
            if (value.Length >= scheme.Length && Ascii.EqualsIgnoreCase(value.AsSpan(0, scheme.Length), scheme))
                return scheme.Length;
        return 0;
    }

    private static bool IsLocalPart(string local) =>
        Encoding.UTF8.GetByteCount(local) <= MaxLocalOctets
        && Array.TrueForAll(local.Split('.'), atom => atom.Length > 0 && AllRunes(atom, IsAtomRune));

    private static bool IsEmailDomain(string domain)
    {
        var labels = domain.Split('.');
        return labels.Length > 1 && !IsNumber(labels[^1]) && Array.TrueForAll(labels, IsLabel);
    }

    private static bool IsAuthority(string authority)
    {
        if (authority.StartsWith('['))
        {
            var close = authority.IndexOf(']');
            return close > 0 && IsIPv6(authority[1..close]) && IsPortSuffix(authority[(close + 1)..]);
        }

        var colon = authority.IndexOf(':');
        return colon < 0 ? IsHost(authority) : IsHost(authority[..colon]) && IsPortSuffix(authority[colon..]);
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

    private static bool IsHost(string host)
    {
        if (host.Length > MaxHostLength) return false;

        var labels = host.Split('.');
        return IsNumber(labels[^1])
            ? labels.Length == 4 && Array.TrueForAll(labels, IsOctet)
            : Array.TrueForAll(labels, IsLabel);
    }

    private static bool IsOctet(string part) =>
        byte.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out _)
        && (part.Length == 1 || part[0] != '0');

    private static bool IsNumber(string label) => label.Length > 0 && AllRunes(label, Rune.IsDigit);

    private static bool IsLabel(string label)
    {
        if (label.Length == 0 || label[0] == '-' || label[^1] == '-') return false;
        if (!AllRunes(label, IsLabelRune)) return false;

        Rune.DecodeFromUtf16(label, out var first, out _);
        return !IsMark(first) && CodePoints(label) <= MaxLabelLength;
    }

    private static int CodePoints(string text)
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
            is not (UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.Surrogate
                or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned or UnicodeCategory.SpaceSeparator
                or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator);
    }

    private static bool IsUrlRune(Rune rune) =>
        !Rune.IsWhiteSpace(rune) && !Rune.IsControl(rune)
        && (IsJoiner(rune) || Rune.GetUnicodeCategory(rune) != UnicodeCategory.Format)
        && rune.Value is not ('\\' or '<' or '>' or '"');
}
