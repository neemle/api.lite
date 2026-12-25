namespace Neemle.ApiLite;

[Flags]
public enum McpEventDelivery
{
    Poll = 1,
    Push = 2,
    Webhook = 4,
}
