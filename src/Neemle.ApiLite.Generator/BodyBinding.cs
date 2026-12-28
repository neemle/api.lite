using System.Collections.Generic;

namespace Neemle.ApiLite.Generator;

internal sealed record BodyBinding(
    string TypeFull, string Name, string? JsonContext, string BodyTypeName, bool Validate = false,
    string ArgumentValidation = "Neemle.ApiLite.McpArgumentValidation",
    IReadOnlyList<EndpointEmit.MapValueCheck>? Maps = null, bool Underlying = false, bool ValueType = false,
    string Validator = "Validate", string? Shape = null, bool ListErrors = false);
