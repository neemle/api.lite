namespace Neemle.ApiLite;

// A registration the registry refused. The message names the tool; nothing of the refused change was published.
public sealed class McpRegistryException(string message) : Exception(message);
