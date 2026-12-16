namespace Neemle.ApiLite.Validation;

/// <summary>
/// Marks a member whose value is a nested object that is checked with its own rules. The generated validator runs the
/// rules of the member's type, in the position of the member, and refuses the request with the first message it finds,
/// as for any other rule. The marker has no message and no code of its own: the nested rule's text and code are used,
/// and a <c>{Field}</c> placeholder of a nested rule names the path from the body (<c>address.city</c>).
/// </summary>
/// <remarks>
/// The member's type is a class or a record class of this project that has no type parameters and carries at least one
/// validation attribute. A nested object without this attribute is not checked, and a null nested object is skipped.
/// On an <c>Optional&lt;T&gt;</c> the nested object is checked when it is present and not null. A cycle of nested
/// objects (A to B and back to A, or A to A) is not cascaded: every <c>[Valid]</c> member on the cycle is left out.
/// Any other member type is reported as APILITE042.
/// </remarks>
[System.AttributeUsage(System.AttributeTargets.Property | System.AttributeTargets.Parameter)]
public sealed class ValidAttribute : System.Attribute
{
}
