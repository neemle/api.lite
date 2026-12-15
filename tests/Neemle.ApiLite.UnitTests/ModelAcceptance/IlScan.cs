using System.Reflection;
using System.Reflection.Emit;

namespace Neemle.ApiLite.Tests;

internal static class IlScan
{
    private const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance
        | BindingFlags.Static | BindingFlags.DeclaredOnly;

    private static readonly Dictionary<short, OpCode> Codes = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(field => (OpCode)field.GetValue(null)!)
        .ToDictionary(code => code.Value);

    internal static IEnumerable<MethodBase> Bodies(Type type) =>
        type.GetConstructors(Declared).Cast<MethodBase>().Concat(type.GetMethods(Declared));

    internal static IEnumerable<(OpCode Code, int Operand)> Walk(byte[] il)
    {
        var at = 0;
        while (at < il.Length)
        {
            var code = il[at] == 0xFE ? Codes[(short)(0xFE00 | il[at + 1])] : Codes[il[at]];
            at += il[at] == 0xFE ? 2 : 1;
            var size = Size(code.OperandType, il, at);
            var operand = size > 0 && code.OperandType is not OperandType.InlineSwitch ? Operand(il, at, size) : 0;
            yield return (code, operand);
            at += size;
        }
    }

    internal static IEnumerable<MemberInfo> Members(MethodBase method)
    {
        var module = method.Module;
        var owner = method.DeclaringType!;
        var typeArguments = owner.IsGenericTypeDefinition ? owner.GetGenericArguments() : null;
        var methodArguments = method.IsGenericMethodDefinition ? method.GetGenericArguments() : null;
        foreach (var (code, operand) in Instructions(method))
            if (code.OperandType is OperandType.InlineMethod or OperandType.InlineField or OperandType.InlineType
                or OperandType.InlineTok)
                if (module.ResolveMember(operand, typeArguments, methodArguments) is { } member && !Tracker(member))
                    yield return member;
    }

    internal static IEnumerable<string> Strings(MethodBase method) =>
        Instructions(method).Where(i => i.Code.OperandType == OperandType.InlineString)
            .Select(i => method.Module.ResolveString(i.Operand));

    internal static IEnumerable<OpCode> Opcodes(MethodBase method) => Instructions(method).Select(i => i.Code);

    private static bool Tracker(MemberInfo member) =>
        (member as Type ?? member.DeclaringType)?.Namespace?.StartsWith("Coverlet.", StringComparison.Ordinal) == true;

    private static IEnumerable<(OpCode Code, int Operand)> Instructions(MethodBase method) =>
        method.GetMethodBody()?.GetILAsByteArray() is { } il ? Walk(il) : [];

    private static int Operand(byte[] il, int at, int size) =>
        size == 4 ? BitConverter.ToInt32(il, at) : size == 2 ? BitConverter.ToInt16(il, at) : il[at];

    private static int Size(OperandType type, byte[] il, int at) => type switch
    {
        OperandType.InlineNone => 0,
        OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
        OperandType.InlineVar => 2,
        OperandType.InlineI8 or OperandType.InlineR => 8,
        OperandType.InlineSwitch => 4 + (4 * BitConverter.ToInt32(il, at)),
        _ => 4,
    };
}
