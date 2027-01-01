using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml;

namespace Neemle.ApiLite.Generator;

internal static class ProtocolNames
{
    internal const string Grpc = "gRPC";
    internal const string Soap = "SOAP";

    internal const string ListHolder = "List";
    internal const string MapHolder = "Map";
    internal const string ItemHolder = "Item";
    internal const string ValueWrapper = "Value";
    internal const string HeldCollection = "values";
    internal const string HeldValue = "value";
    internal const string ResultField = "result";

    private const string ControllerSuffix = "Controller";

    private static readonly Regex Identifier = new(@"^[A-Za-z_][A-Za-z0-9_]*\z");
    private static readonly Regex Packaged = new(@"^[A-Za-z][A-Za-z0-9_]*(\.[A-Za-z][A-Za-z0-9_]*)*\z");
    private static readonly Regex AsciiXmlName = new(@"^[A-Za-z_][A-Za-z0-9_.\-]*\z");

    internal static string Package(string assembly) =>
        new(assembly.ToLowerInvariant().Select(c => Kept(c) ? c : '_').ToArray());

    internal static string Service(string controller) =>
        controller.EndsWith(ControllerSuffix, StringComparison.Ordinal)
            ? controller.Substring(0, controller.Length - ControllerSuffix.Length)
            : controller;

    internal static string SoapNamespace(string package, string service) => "urn:" + package + ":" + service;

    internal static string SoapAction(string space, string operation) => space + "/" + operation;

    internal static string Request(string protocol, string service, string operation) =>
        protocol == Grpc ? service + operation + "Request" : operation;

    internal static string Response(string protocol, string service, string operation) =>
        (protocol == Grpc ? service + operation : operation) + "Response";

    internal static string Input(string type) => type + "Input";

    internal static string EnumValue(string enumeration, string member) => enumeration + "_" + member;

    internal static string Nested(string field, string suffix) => Capitalised(field.Split('_')) + suffix;

    internal static string JsonName(string field)
    {
        var parts = field.Split('_');
        return parts[0] + Capitalised(parts.Skip(1));
    }

    internal static string EnumKey(string member) => Capitalised(member.ToLowerInvariant().Split('_'));

    internal static bool IsCallName(string protocol, string name) =>
        (protocol == Grpc ? Identifier : AsciiXmlName).IsMatch(name);

    internal static bool IsName(string protocol, string name) =>
        protocol == Grpc ? Identifier.IsMatch(name) : IsXmlName(name);

    internal static bool IsPackage(string package) => Packaged.IsMatch(package);

    internal static bool IsNamespace(string space) =>
        space.All(c => c is > ' ' and < '\u007f') && Uri.IsWellFormedUriString(space, UriKind.Absolute);

    private static string Capitalised(IEnumerable<string> parts) =>
        string.Concat(parts.Where(part => part.Length > 0)
            .Select(part => char.ToUpperInvariant(part[0]) + part.Substring(1)));

    private static bool IsXmlName(string name) =>
        XmlConvert.IsStartNCNameChar(name.FirstOrDefault()) && name.All(XmlConvert.IsNCNameChar);

    private static bool Kept(char c) => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '_' or '.';
}
