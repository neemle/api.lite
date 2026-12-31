using System;
using System.Collections.Generic;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;

namespace Neemle.ApiLite.Generator;

internal sealed record BodyBinding(
    string TypeFull, string Name, string? JsonContext, string BodyTypeName, bool Validate = false,
    string ArgumentValidation = "Neemle.ApiLite.McpArgumentValidation",
    IReadOnlyList<EndpointEmit.MapValueCheck>? Maps = null, bool Underlying = false, bool ValueType = false,
    string Validator = "Validate", string? Shape = null, bool ListErrors = false)
{
    // What the body steps read, and where they refuse. REST's own is BodyEmit.Rest.
    //   Sent     the request; or, over bytes, a byte[] expression holding the body as UTF-8 JSON, empty when none
    //            was sent
    //   Request  Sent is a request: its content type and charset are judged, and it is read by awaiting
    internal sealed record Source(CsExpression Sent, bool Request, Sink Refuse);

    // Each gives the statements that answer a refusal and leave the method.
    //   Text     a fixed refusal text
    //   Message  a text found while serving: the first broken rule's; over bytes also a missing member's
    //   Answer   an {"error":...} body a runtime check made. A configured map's from either source (that check is
    //            bound by the application, so its text comes inside the body); over a request also what is missing
    //   Entries  list mode: the ValidationErrorSink that holds every entry
    internal sealed record Sink(
        ArgumentSource.Refusal Text, Func<CsExpression, CsStatement[]> Message,
        Func<CsExpression, CsStatement[]> Answer, Func<CsExpression, CsStatement[]> Entries);
}
