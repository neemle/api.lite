namespace Neemle.ApiLite;

public sealed class McpOptions
{
    private McpEras eras = McpEras.Legacy;

    public McpEras Eras
    {
        get => eras;
        set => eras = Enum.IsDefined(value)
            ? value
            : throw new ArgumentOutOfRangeException(nameof(value), value, "Eras is Legacy, Modern or Both");
    }
}
