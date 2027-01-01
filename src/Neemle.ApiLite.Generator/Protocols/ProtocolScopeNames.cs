using System.Collections.Generic;
using System.Linq;

namespace Neemle.ApiLite.Generator;

internal static class ProtocolScopeNames
{
    internal static IEnumerable<Entry> Of(IReadOnlyList<ProtocolOperation> scope)
    {
        var read = scope.Select(one => (Operation: one, Contents: ProtocolContents.Of(one))).ToList();
        var types = ProtocolTypeNames.Of([.. read.Select(one => one.Contents)]);
        return read.SelectMany(one => Called(one.Operation)
            .Concat(Declared(one.Operation, one.Contents, types))
            .Concat(Values(one.Operation, one.Contents))
            .Concat(one.Contents.Fields.Select(field =>
                new Entry(field.Name, "the field name of " + field.Owner, false, true, one.Operation))));
    }

    private static IEnumerable<Entry> Called(ProtocolOperation operation)
    {
        var of = " of the operation " + operation.Name + " of the service " + operation.Owner.Name;
        yield return new Entry(operation.Request, "the request" + of, true, false, operation);
        yield return new Entry(operation.Response, "the response" + of, true, false, operation);
        if (operation.Protocol == ProtocolNames.Grpc)
            yield return new Entry(
                operation.Owner.Name, "the service " + operation.Owner.Name, true, false, operation);
    }

    private static IEnumerable<Entry> Declared(
        ProtocolOperation operation, ProtocolContents contents, ProtocolTypeNames types) =>
        contents.Requests
            .Select(message => new Entry(
                types.Request(message),
                (types.Differs(message) ? "the request side of the type " : "the type ")
                    + ProtocolContents.Plain(message.Id),
                true, true, operation))
            .Concat(contents.Results.Select(message => new Entry(
                message.Name, "the type " + ProtocolContents.Plain(message.Id), true, true, operation)))
            .Concat(contents.Enums.Select(one => new Entry(
                one.Name, "the enum " + ProtocolContents.Plain(one.Id), true, true, operation)));

    private static IEnumerable<Entry> Values(ProtocolOperation operation, ProtocolContents contents) =>
        contents.Enums
            .Where(_ => operation.Protocol == ProtocolNames.Grpc)
            .SelectMany(one => one.Members.Select(member => new Entry(
                ProtocolNames.EnumValue(one.Name, member.Name),
                "the value " + member.Name + " of the enum " + one.Name, true, true, operation)));

    internal sealed record Entry(string Name, string Owner, bool Shared, bool Spelled, ProtocolOperation By);
}
