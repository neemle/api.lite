namespace Neemle.ApiLite;

// One long text body in structuredContent, stated the way its prose rendering treats it: carried (its characters are in
// this response, cut at the same cap the prose applies) or announced (named with its presence and length, its characters
// left for another call). Text is written if and only if the body is carried, and is null there if and only if the body
// is unset, so a missing key, a null and a string are three different statements.
public sealed record McpBodyPreview
{
    public required bool Present { get; init; }

    // The true length of the stored body, never the length of a cut text.
    public required int Length { get; init; }

    public required bool PresentInText { get; init; }

    // True when the text was cut at the cap; the prose cut and this one are the same cut.
    public required bool TruncatedInText { get; init; }

    [WireIgnore(Condition = WireIgnoreCondition.WhenWritingDefault)]
    public Optional<string> Text { get; init; }

    // The body's characters, whole when cap is int.MaxValue and otherwise cut at cap.
    public static McpBodyPreview Carried(string? value, int cap) => new()
    {
        Present = value is not null,
        Length = value?.Length ?? 0,
        PresentInText = true,
        TruncatedInText = value is not null && value.Length > cap,
        Text = Optional<string>.Of(value is null || value.Length <= cap ? value : value[..cap]),
    };

    public static McpBodyPreview Announced(string? value) => new()
    {
        Present = value is not null,
        Length = value?.Length ?? 0,
        PresentInText = false,
        TruncatedInText = false,
        Text = Optional<string>.Absent,
    };
}
