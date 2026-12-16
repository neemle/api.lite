namespace Neemle.ApiLite.Validation;

/// <summary>
/// Marks a member whose value is a nested object that is checked with its own rules. The generated validator runs the
/// rules of the member's type, in the position of the member, and refuses the request with the first message it finds,
/// as for any other rule. The marker has no message and no code of its own: the nested rule's text and code are used,
/// and a <c>{Field}</c> placeholder of a nested rule names the path from the body (<c>address.city</c>).
/// </summary>
/// <remarks>
/// The member's type is a class or a record class of this project that has no type parameters and carries at least one
/// validation attribute, or an <c>Optional&lt;T&gt;</c> of such a class. A nested object without this attribute is not
/// checked, and a null nested object is skipped: this attribute does not refuse it, so check it in the action. A member
/// is checked by its declared type, so the extra rules of a derived instance are not run. On an
/// <c>Optional&lt;T&gt;</c> the nested object is checked when it is present and not null. A cycle of nested objects
/// (A to B and back to A, or A to A) is not cascaded: every <c>[Valid]</c> member on the cycle is left out. A nested
/// object in the body of an MCP tool is not bound: a
/// constructor-bound one is APILITE007 and a member the tool does not bind is APILITE033. Any other member type,
/// a <c>Clearable&lt;T&gt;</c> included, is reported as APILITE042.
/// </remarks>
[System.AttributeUsage(System.AttributeTargets.Property | System.AttributeTargets.Parameter)]
public sealed class ValidAttribute : System.Attribute
{
}
