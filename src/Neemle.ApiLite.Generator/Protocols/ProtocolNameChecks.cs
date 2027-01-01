using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal static class ProtocolNameChecks
{
    internal static IEnumerable<Diagnostic> Of(IEnumerable<ProtocolOperation> operations) =>
        operations.OrderBy(one => one.Action.Signature, StringComparer.Ordinal)
            .GroupBy(one => one.Protocol, StringComparer.Ordinal)
            .SelectMany(protocol => Found(protocol.ToList()))
            .DistinctBy(found => (found.What, found.Protocol, found.Reason, found.Declaration))
            .Select(found => ProtocolDiagnostics.Refusal(found.Site, found.What, found.Protocol, found.Reason));

    private static IEnumerable<Finding> Found(List<ProtocolOperation> operations) =>
        operations.SelectMany(one => one.Action.Refusals.Select(reason => OfAction(one, reason)))
            .Concat(operations.SelectMany(Invalid))
            .Concat(SameServices(operations))
            .Concat(SameOperations(operations))
            .Concat(operations.Where(one => one.Protocol == ProtocolNames.Grpc).SelectMany(Compiled))
            .Concat(operations.GroupBy(one => one.Scope, StringComparer.Ordinal)
                .SelectMany(scope => Names(ProtocolScopeNames.Of(scope.ToList()).ToList())));

    private static IEnumerable<Finding> Invalid(ProtocolOperation operation)
    {
        var grpc = operation.Protocol == ProtocolNames.Grpc;
        var (service, space) = (operation.Owner.Name, operation.Owner.Namespace);
        if (!ProtocolNames.IsCallName(operation.Protocol, service))
            yield return OfService(operation, "'" + service + "' is no valid " + operation.Protocol
                + " service name; name the service on " + OnService(operation));
        else if (!grpc && !ProtocolNames.IsNamespace(space))
            yield return OfService(operation, "the namespace '" + space
                + "' is no absolute URI of ASCII characters; name another one on [SoapService]");
        if (grpc && !ProtocolNames.IsPackage(space))
            yield return OfService(operation, "the package '" + space + "' has a segment that does not start with a "
                + "letter, or a character other than letters, digits and '_'; name the package on [GrpcService]");
        if (!ProtocolNames.IsCallName(operation.Protocol, operation.Name))
            yield return OfAction(operation, "'" + operation.Name + "' is no valid " + operation.Protocol
                + " operation name; name it on " + OnAction(operation));
    }

    private static IEnumerable<Finding> SameServices(List<ProtocolOperation> operations) =>
        operations.GroupBy(one => one.Owner.Name, StringComparer.Ordinal)
            .Select(named => named.DistinctBy(one => one.Owner.Type).ToList())
            .Where(classes => classes.Count > 1)
            .Select(classes => OfService(classes[0], "the classes "
                + string.Join(" and ", classes.Select(one => one.Owner.Type)) + " both give a service named '"
                + classes[0].Owner.Name + "'; rename one, or name it on " + OnService(classes[0])));

    private static IEnumerable<Finding> SameOperations(List<ProtocolOperation> operations) =>
        operations.GroupBy(one => (one.Owner.Type, one.Name))
            .Select(named => named.DistinctBy(one => one.Action.Signature).ToList())
            .Where(methods => methods.Count > 1)
            .Select(methods => OfAction(methods[0], "the methods "
                + string.Join(" and ", methods.Select(one => one.Action.Signature)) + " both give the operation '"
                + methods[0].Name + "' of the service '" + methods[0].Owner.Name + "'; rename one, or name it on "
                + OnAction(methods[0])));

    private static IEnumerable<Finding> Compiled(ProtocolOperation operation)
    {
        var contents = ProtocolContents.Of(operation);
        return SameJsonNames(operation, contents).Concat(SameEnumValues(operation, contents));
    }

    private static IEnumerable<Finding> SameJsonNames(ProtocolOperation operation, ProtocolContents contents) =>
        contents.Fields
            .GroupBy(field => (field.Message, Json: ProtocolNames.JsonName(field.Name)))
            .Select(alike => (alike.Key.Json, Fields: alike.Select(field => field.Name)
                .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList()))
            .Where(alike => alike.Fields.Count > 1)
            .Select(alike => OfAction(operation, "the fields '" + string.Join("' and '", alike.Fields)
                + "' of one message have one protobuf JSON name, '" + alike.Json + "'; rename one"));

    private static IEnumerable<Finding> SameEnumValues(ProtocolOperation operation, ProtocolContents contents) =>
        contents.Enums.SelectMany(one => one.Members
            .GroupBy(member => ProtocolNames.EnumKey(member.Name), StringComparer.Ordinal)
            .Where(alike => alike.Select(member => member.Value).Distinct().Count() > 1)
            .Select(alike => OfAction(operation, "the values '"
                + string.Join("' and '", alike.Select(member => member.Name)) + "' of the enum " + one.Name
                + " are one value name to protobuf, '" + alike.Key + "'; rename one")));

    private static IEnumerable<Finding> Names(List<ProtocolScopeNames.Entry> entries) =>
        entries
            .Where(entry => entry.Spelled && !ProtocolNames.IsName(entry.By.Protocol, entry.Name))
            .Select(entry => OfAction(entry.By, "'" + entry.Name + "', " + entry.Owner + ", is no valid "
                + entry.By.Protocol + " name; rename it"))
            .Concat(entries.Where(entry => entry.Shared)
                .GroupBy(entry => entry.Name, StringComparer.Ordinal)
                .Select(named => named.DistinctBy(entry => entry.Owner)
                    .OrderBy(entry => entry.Owner, StringComparer.Ordinal).ToList())
                .Where(owners => owners.Count > 1)
                .Select(owners => OfAction(owners[0].By, "the name '" + owners[0].Name + "' is given to "
                    + string.Join(" and to ", owners.Select(entry => entry.Owner)) + "; " + WayOut(owners))));

    private static string WayOut(IReadOnlyList<ProtocolScopeNames.Entry> owners) =>
        owners.Count(owner => owner.Spelled) > 1
            ? "no marker names a type, so rename one, or declare a type of its own where one is a closing of a "
                + "generic type"
            : "give one another name on its marker, or rename the type";

    private static string OnAction(ProtocolOperation operation) =>
        operation.Protocol == ProtocolNames.Grpc ? "[Grpc]" : "[Soap]";

    private static string OnService(ProtocolOperation operation) =>
        operation.Protocol == ProtocolNames.Grpc ? "[GrpcService]" : "[SoapService]";

    private static Finding OfAction(ProtocolOperation operation, string reason) =>
        new(operation.Action.Display, operation.Protocol, reason, operation.Action.Site, operation.Action.Signature);

    private static Finding OfService(ProtocolOperation operation, string reason) =>
        new(operation.Owner.Type, operation.Protocol, reason, operation.Action.Site, "");

    private sealed record Finding(
        string What, string Protocol, string Reason, DeclarationLocation Site, string Declaration);
}
