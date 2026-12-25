namespace Neemle.ApiLite;

/// <summary>
/// An event source refuses a member of a publication or of a read. The message never repeats what the member held.
/// </summary>
public sealed class McpEventRefusedException(string member, string message) : Exception(message)
{
    /// <summary>The refused member by its wire name, for example cursor or maxEvents.</summary>
    public string Member { get; } = member;

    internal static McpEventRefusedException Invalid(string member) => new(member, $"Invalid params: {member}");
}
