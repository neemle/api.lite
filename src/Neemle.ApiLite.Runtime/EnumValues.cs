using System.Globalization;

namespace Neemle.ApiLite;

// Which numbers an enum of a request body takes: a value a member names and, on a [Flags] enum, a combination of them.
internal static class EnumValues
{
    internal const string NotDefined = "The request body holds a number that its enum does not define.";

    internal static bool Defines(Type type, ulong sent)
    {
        var flags = type.IsDefined(typeof(FlagsAttribute), false);
        var unsigned = Type.GetTypeCode(type) == TypeCode.UInt64;
        var covered = 0UL;
        var members = Enum.GetValuesAsUnderlyingType(type);
        for (var at = 0; at < members.Length; at++)
        {
            var defined = Bits(members.GetValue(at)!, unsigned);
            if (defined == sent) return true;
            if (flags && (defined & sent) == defined) covered |= defined;
        }
        return flags && sent != 0 && covered == sent;
    }

    internal static ulong Bits(object value, bool unsigned) => unsigned
        ? Convert.ToUInt64(value, CultureInfo.InvariantCulture)
        : unchecked((ulong)Convert.ToInt64(value, CultureInfo.InvariantCulture));
}
