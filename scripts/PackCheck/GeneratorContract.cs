namespace PackCheck;

// One attribute-carrying type the packed generator assembly must hold (GeneratorDll): the type's name, the attribute
// that makes the compiler run it, how the attribute reads in a failure line, and the code the failure carries.
internal sealed record GeneratorContract(
    string Type, string AttributeNamespace, string Attribute, string Shown, string Code);
