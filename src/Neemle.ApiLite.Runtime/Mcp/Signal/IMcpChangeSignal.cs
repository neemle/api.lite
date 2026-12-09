namespace Neemle.ApiLite;

// The port the registry (and a host) tells "something changed" through, and a subscriber learns it through. A signal
// carries a kind and nothing else: no tool name, no schema, no version, so a subscriber that wants the new state reads
// it from the registry. Delivery is at most once and not durable: a publication with no subscriber is dropped, and a
// subscriber that comes later is not told of it.
//
// Contract of an adapter. Publish must not throw and must not wait for a subscriber: the registry calls it right after
// a mutation has been applied, and a throw there would report a refusal for a change that stands. A subscriber that
// throws or that never returns must not keep Publish, or another subscriber, from being served. The in-memory adapter
// keeps that contract; an adapter that talks to a bus has to catch its own transport's failures.
//
// The registry publishes ToolsChanged once per applied mutation and once per applied batch, after the new snapshot is
// the current one. A refused mutation or batch publishes nothing, and neither does an empty batch (or any batch that
// leaves the snapshot as it was): nothing changed, so nothing is signalled. A host that changes something the registry
// does not know about (for example a configured-map definition) calls Publish(ToolsChanged) itself.
public interface IMcpChangeSignal
{
    void Publish(McpSignalKind kind);

    // The handler is called on a thread of its own, never on the publisher's; the subscription ends when the returned
    // object is disposed, and the handler is not called for anything published after that.
    IDisposable Subscribe(Action<McpSignalKind> handler);
}
