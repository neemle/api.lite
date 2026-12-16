namespace Neemle.ApiLite;

// What a change signal says happened. A kind is all a signal carries: no tool name, no schema, no version.
public enum McpSignalKind
{
    ToolsChanged = 1,
    EventsChanged = 2,
}
