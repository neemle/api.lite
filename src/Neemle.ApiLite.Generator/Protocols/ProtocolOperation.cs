namespace Neemle.ApiLite.Generator;

internal sealed record ProtocolOperation(
    string Protocol, ProtocolOperation.Source Action, ProtocolOperation.Service Owner, string Name, WireShape Shape)
{
    internal string Request => ProtocolNames.Request(Protocol, Owner.Name, Name);

    internal string Response => ProtocolNames.Response(Protocol, Owner.Name, Name);

    internal string SoapAction => ProtocolNames.SoapAction(Owner.Namespace, Name);

    internal string Scope => Protocol == ProtocolNames.Grpc ? Owner.Namespace : Owner.Type;

    internal sealed record Source(
        string Display, string Signature, EquatableArray<string> Sent, EquatableArray<string> Refusals,
        DeclarationLocation Site);

    internal sealed record Service(string Type, string Name, string Namespace);
}
