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
    internal sealed record Source(CsExpression Sent, bool IsRequest, Sink Refuse);

    internal sealed record Sink(
        ArgumentSource.Refusal Text, Func<CsExpression, CsStatement[]> Message,
        Func<CsExpression, CsStatement[]> ErrorBody, Func<CsExpression, CsStatement[]> Entries);
}
