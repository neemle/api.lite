// APIL-226: the .NET client of the SOAP probe. Raw envelopes for what a well-behaved client never sends, and the calls
// of the client dotnet-svcutil wrote (Reference.cs, unchanged). One PASS or FAIL line per case.
using System.Net;
using System.Net.Sockets;
using System.ServiceModel;
using System.ServiceModel.Channels;
using System.ServiceModel.Description;
using System.ServiceModel.Dispatcher;
using System.Text;
using System.Xml.Linq;
using Probe.Generated;

var host = Environment.GetEnvironmentVariable("SERVER_HOST") ?? "server";
var root = $"http://{host}:8080";
using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
var failed = 0;

// The witness of "no outside call": a listener of this container that hands out a DTD to whoever asks.
var connections = 0;
var listener = new TcpListener(IPAddress.Any, 9999);
listener.Start();
_ = Task.Run(async () =>
{
    while (true)
    {
        // One broken connection must not end the loop: a dead witness would count nothing and every case would pass.
        try
        {
            using var socket = await listener.AcceptTcpClientAsync();
            Interlocked.Increment(ref connections);
            var stream = socket.GetStream();
            _ = await stream.ReadAsync(new byte[4096]);
            const string dtd = "<!ENTITY ext \"from-outside\">";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(
                $"HTTP/1.1 200 OK\r\nContent-Type: application/xml-dtd\r\nContent-Length: {dtd.Length}\r\nConnection: close\r\n\r\n{dtd}"));
        }
        catch (Exception error) when (error is IOException or SocketException)
        {
            Console.WriteLine($"INFO the witness listener: {error.Message}");
        }
    }
});
var self = (await Dns.GetHostAddressesAsync(Dns.GetHostName()))
    .First(address => address.AddressFamily == AddressFamily.InterNetwork);
var outside = $"http://{self}:9999";

await Case("listener", async () =>
{
    var text = await http.GetStringAsync(outside + "/control");
    await Task.Delay(200);
    Check(connections == 1 && text.Contains("from-outside"), $"the listener saw {connections} connections");
});

await Case("served-wsdl", async () =>
{
    var served = await http.GetByteArrayAsync(root + "/soap/Orders?wsdl");
    var generatedFrom = await File.ReadAllBytesAsync("/app/Orders.wsdl");
    Check(served.AsSpan().SequenceEqual(generatedFrom),
        $"served {served.Length} bytes, the generator read {generatedFrom.Length}:\n{Encoding.UTF8.GetString(served)}");
});

foreach (var v in new[] { 11, 12 })
{
    await Case($"raw-echo-{v}", async () =>
    {
        const string value = "  a & <b>\r\n\tтест 𝔸 ";
        var sent = Order(note: "<o:note>  a &amp; &lt;b&gt;&#xD;\n\tтест 𝔸 </o:note>");
        var result = await Placed(v, sent);
        Check(Member(result, "noteState") == "value" && Member(result, "note") == value, $"note: {result}");
        Check(Member(result, "total") == "12345678901234567890.123456789", $"total: {result}");
        Check(Member(result, "quantity") == "9223372036854775807", $"quantity: {result}");
        Check(Member(result, "dueAt") == "2026-12-31T23:59:59.1234567+02:00", $"dueAt: {result}");
        var tags = result.Elements(Ns.Orders + "tags").Select(tag => tag.Value).ToArray();
        Check(tags.SequenceEqual(new[] { "one", "   ", "" }), $"tags: {result}");
        Check(result.Elements(Ns.Orders + "lines").Count() == 2, $"lines: {result}");

        var absent = await Placed(v, Order(note: ""));
        Check(Member(absent, "noteState") == "absent" && absent.Element(Ns.Orders + "note") is null, $"{absent}");
        var nil = await Placed(v, Order(note: "<o:note i:nil=\"true\"/>"));
        var echoed = nil.Element(Ns.Orders + "note")?.Attribute(XName.Get("nil", "http://www.w3.org/2001/XMLSchema-instance"));
        Check(Member(nil, "noteState") == "null" && echoed?.Value == "true", $"{nil}");
    });

    await Case($"raw-fault-{v}", async () =>
    {
        var (status, body) = await Send(v, Envelope(v, "<o:CancelOrder><o:id>404</o:id></o:CancelOrder>"), "CancelOrder");
        Refused(v, status, body, "NotFound");
        Check(body.Contains("Order not found."), body);
        var (ok, answer) = await Send(v, Envelope(v, "<o:CancelOrder><o:id>1</o:id></o:CancelOrder>"), "CancelOrder");
        Check(ok == 200 && answer.Contains("CancelOrderResponse"), $"{ok} {answer}");
    });

    await Case($"bad-data-{v}", async () =>
    {
        foreach (var message in new[]
        {
            Envelope(v, Order(note: "<o:note>a</o:note><o:note>b</o:note>")),
            Envelope(v, Order(note: "<o:unknown/>")),
            Envelope(v, Order(note: "").Replace("<o:express>true</o:express>", "<o:express>yes</o:express>")),
            Envelope(v, Order(note: "").Replace("<o:total>12345678901234567890.123456789</o:total>", "<o:total i:nil=\"true\"/>")),
            Envelope(v, "<o:Nothing/>"),
            "not xml",
        })
        {
            var (status, body) = await Send(v, message);
            Refused(v, status, body);
        }

        var (other, fault) = await Send(v, Envelope(v, Order()), "CancelOrder");
        Refused(v, other, fault);
    });

    // AC5. Each refusal is followed by a good call.
    await Case($"dtd-internal-{v}", async () =>
    {
        const string declared = "<!DOCTYPE s:Envelope [<!ENTITY x \"inside\">]>";
        await Refusal(v, Envelope(v, Order(note: "<o:note>&x;</o:note>"), prolog: declared));
        // A DTD nothing refers to is refused too: a reader that only trips over an unknown entity would take these.
        await Refusal(v, Envelope(v, Order(), prolog: declared));
        await Refusal(v, Envelope(v, Order(), prolog: "<!DOCTYPE s:Envelope>"));
    });

    await Case($"dtd-external-{v}", async () =>
    {
        var before = connections;
        var note = "<o:note>&ext;</o:note>";
        foreach (var doctype in new[]
        {
            $"<!DOCTYPE s:Envelope SYSTEM \"{outside}/subset-{v}.dtd\">",
            $"<!DOCTYPE s:Envelope [<!ENTITY ext SYSTEM \"{outside}/general-{v}\">]>",
            $"<!DOCTYPE s:Envelope [<!ENTITY % p SYSTEM \"{outside}/parameter-{v}.dtd\"> %p;]>",
        })
        {
            var (status, body) = await Send(v, Envelope(v, Order(note: note), prolog: doctype));
            await Task.Delay(300);
            Check(connections == before, $"the server called out ({connections - before}) for {doctype}: {status} {body}");
            Refused(v, status, body);
            await Alive(v);
        }

        // The witness still counts after the requests it saw nothing of.
        var last = connections;
        await http.GetStringAsync(outside + "/control");
        await Task.Delay(200);
        Check(connections == last + 1, "the witness no longer counts");
    });

    await Case($"entity-bomb-{v}", async () =>
    {
        // Ten times nine levels is the classic bomb; four levels is small enough that a parser which allows a DTD
        // takes it, so this case fails if the DTD is ever let in.
        foreach (var levels in new[] { 9, 4 })
        {
            var entities = new StringBuilder("<!ENTITY e0 \"lol\">");
            for (var level = 1; level <= levels; level++)
            {
                entities.Append($"<!ENTITY e{level} \"{string.Concat(Enumerable.Repeat($"&e{level - 1};", 10))}\">");
            }

            await Refusal(v, Envelope(
                v, Order(note: $"<o:note>&e{levels};</o:note>"), prolog: $"<!DOCTYPE s:Envelope [{entities}]>"));
        }
    });

    await Case($"deep-nesting-{v}", async () =>
    {
        var (status, body) = await Send(v, Envelope(v, Order(), header: Nested(20)));
        Check(status == 200, $"20 levels in a header: {status} {body}");
        await Refusal(v, Envelope(v, Order(), header: Nested(33)));
        await Refusal(v, Envelope(v, Order(), header: Nested(5000)));
    });

    await Case($"processing-instruction-{v}", async () =>
    {
        await Refusal(v, Envelope(v, Order(), prolog: "<?probe before?>"));
        await Refusal(v, Envelope(v, Order(note: "<o:note>a<?probe inside?>b</o:note>")));
        await Refusal(v, Envelope(v, Order(), header: "<?probe header?>"));
        await Refusal(v, Envelope(v, Order()) + "<?probe after?>");
    });

    await Case($"too-large-{v}", async () =>
    {
        var (status, body) = await Send(v, Envelope(v, Order(), header: Padding(60_000)));
        Check(status == 200, $"below the limit: {status} {body}");
        foreach (var (size, chunked) in new[] { (70_000, false), (70_000, true), (1_000_000, false), (1_000_000, true) })
        {
            var (refused, text) = await Send(v, Envelope(v, Order(), header: Padding(size)), chunked: chunked);
            Check(refused == 413, $"{size} bytes, chunked {chunked}: {refused} {text}");
            await Alive(v);
        }
    });
}

foreach (var v in new[] { 11, 12 })
{
    await Case($"gen-echo-{v}", async () =>
    {
        var (client, witness) = Generated(v, "/soap/Orders");
        const string note = "  a & <b>\r\n\tтест 𝔸 ";
        var dueAt = new DateTime(2026, 12, 31, 21, 59, 59, DateTimeKind.Utc).AddTicks(1234567);
        var tags = new[] { "one", "   ", "" };
        var lines = new[] { new Line { sku = "A-1", count = 2 }, new Line { sku = "B-2", count = 1 } };
        var result = (await client.PlaceOrderAsync(
            7, "0f8fad5b-d9cb-469f-a165-70867728950e", note, long.MaxValue, 12345678901234567890.123456789m, dueAt,
            true, Priority.High, tags, lines)).result;
        Check(witness.Status == 200, $"status {witness.Status}");
        Check(result.id == 7 && result.ownerId == "0f8fad5b-d9cb-469f-a165-70867728950e", "id or ownerId");
        Check(result.noteState == "value" && result.note == note, $"note {result.noteState} '{result.note}'");
        Check(result.quantitySpecified && result.quantity == long.MaxValue, $"quantity {result.quantity}");
        Check(result.total == 12345678901234567890.123456789m, $"total {result.total}");
        Check(result.dueAt.ToUniversalTime() == dueAt, $"dueAt {result.dueAt:o}");
        Check(result.express && result.priority == Priority.High, "express or priority");
        Check(result.lines.Length == 2 && result.lines[1].sku == "B-2" && result.lines[1].count == 1, "lines");
        Check(result.tags.SequenceEqual(tags), $"tags {result.tags.Length}");
        Console.WriteLine(
            $"INFO .NET {v} read the tags as [{string.Join(",", result.tags.Select(tag => $"'{tag}'"))}]");

        // What the generated signature can say about an optional and nillable member: only one "no value".
        var (second, _) = Generated(v, "/soap/Orders");
        var empty = (await second.PlaceOrderAsync(
            7, "0f8fad5b-d9cb-469f-a165-70867728950e", null!, null, 1m, dueAt, false, Priority.Low,
            Array.Empty<string>(), Array.Empty<Line>())).result;
        Console.WriteLine(
            $"INFO .NET {v} null note arrived as noteState '{empty.noteState}', tags read as "
            + (empty.tags is null ? "null" : $"{empty.tags.Length} items"));
        Check(empty.noteState is "null" or "absent" && empty.note is null, $"null note: {empty.noteState}");
    });

    await Case($"gen-fault-{v}", async () =>
    {
        var (client, witness) = Generated(v, "/soap/Orders");
        try
        {
            await client.CancelOrderAsync(404);
            throw new InvalidOperationException("no fault was raised");
        }
        catch (FaultException fault)
        {
            var message = fault.CreateMessageFault();
            var kind = message.HasDetail ? message.GetReaderAtDetailContents().ReadElementContentAsString() : "";
            Console.WriteLine(
                $"INFO .NET {v} fault: {fault.GetType().Name} code {fault.Code.Name} status {witness.Status} "
                + $"reason '{fault.Message}' detail kind '{kind}'");
            Check(fault.Code.Name == (v == 11 ? "Client" : "Sender"), $"code {fault.Code.Name}");
            Check(witness.Status == (v == 11 ? 500 : 400), $"status {witness.Status}");
            Check(fault.Message == "Order not found." && kind == "NotFound", "reason or detail");
        }

        var (next, _) = Generated(v, "/soap/Orders");
        Check(await next.CancelOrderAsync(1), "the call after the fault");
    });
}

// Attack tests of the review pass: provenance APIL-226, FULL, round 1. The reviewer's source, unchanged.
foreach (var v in new[] { 11, 12 })
{
    await Case($"mandatory-header-{v}", async () =>
    {
        var header = "<x:Required xmlns:x=\"urn:unknown\" "
            + "s:mustUnderstand=\"1\"/>";
        var (status, body) = await Send(v,
            Envelope(v, Order(), header: header));

        Check(status == 500, $"mandatory header accepted: {status} {body}");
        var ns = Ns.Soap(v);
        var fault = XDocument.Parse(body).Root!
            .Element(ns + "Body")!.Element(ns + "Fault")!;
        var code = v == 11
            ? fault.Element("faultcode")!
            : fault.Element(ns + "Code")!.Element(ns + "Value")!;
        var parts = code.Value.Split(':');
        Check(parts.Length == 2
            && parts[1] == "MustUnderstand"
            && code.GetNamespaceOfPrefix(parts[0]) == ns, body);
        await Alive(v);
    });
}

foreach (var v in new[] { 11, 12 })
{
    await Case($"fault-witness-namespace-{v}", async () =>
    {
        var (status, body) = await Send(v,
            Envelope(v, "<o:CancelOrder><o:id>404</o:id></o:CancelOrder>"),
            "CancelOrder");
        Refused(v, status, body, "NotFound");

        var ns = Ns.Soap(v);
        var doc = XDocument.Parse(body);
        var fault = doc.Root!.Element(ns + "Body")!.Element(ns + "Fault")!;
        var code = v == 11
            ? fault.Element("faultcode")!
            : fault.Element(ns + "Code")!.Element(ns + "Value")!;
        code.SetAttributeValue(XNamespace.Xmlns + "fake", "urn:wrong");
        code.Value = v == 11 ? "fake:Client" : "fake:Sender";

        var rejected = false;
        try
        {
            Refused(v, status, doc.ToString(), "NotFound");
        }
        catch (InvalidOperationException)
        {
            rejected = true;
        }

        Check(rejected, "Refused accepted a counterfeit fault QName");
    });
}

foreach (var v in new[] { 11, 12 })
{
    await Case($"sku-character-limit-{v}", async () =>
    {
        var sku = string.Concat(Enumerable.Repeat("𝔸", 11));
        var order = Order().Replace("<o:sku>A-1</o:sku>",
            $"<o:sku>{sku}</o:sku>");
        var (status, body) = await Send(v, Envelope(v, order));
        Check(status == 200, $"11 XML characters: {status} {body}");

        var first = XDocument.Parse(body)
            .Descendants(Ns.Orders + "sku").First();
        Check(first.Value == sku, first.Value);
    });
}

// Attack tests of the review pass: provenance APIL-226, FULL, round 2. The reviewer's source, unchanged.
await Case("mandatory-header-detail-11", async () =>
{
    var header = "<x:Required xmlns:x=\"urn:unknown\" "
        + "s:mustUnderstand=\"1\"/>";
    var (status, body) = await Send(11,
        Envelope(11, Order(), header: header));

    Check(status == 500, $"{status} {body}");
    var ns = Ns.Soap(11);
    var fault = XDocument.Parse(body).Root!
        .Element(ns + "Body")!.Element(ns + "Fault")!;
    var code = fault.Element("faultcode")!;
    var parts = code.Value.Split(':');
    Check(parts.Length == 2
        && parts[1] == "MustUnderstand"
        && code.GetNamespaceOfPrefix(parts[0]) == ns, body);
    Check(fault.Element("detail") is null,
        $"Header fault contains body-error detail: {body}");
    await Alive(11);
});

foreach (var v in new[] { 11, 12 })
{
    await Case($"fault-witness-envelope-{v}", async () =>
    {
        var (status, body) = await Send(v,
            Envelope(v, "<o:CancelOrder><o:id>404</o:id></o:CancelOrder>"),
            "CancelOrder");
        Refused(v, status, body, "NotFound");

        var doc = XDocument.Parse(body);
        doc.Root!.Name = XName.Get("Envelope", "urn:wrong");

        var rejected = false;
        try
        {
            Refused(v, status, doc.ToString(), "NotFound");
        }
        catch (InvalidOperationException)
        {
            rejected = true;
        }

        Check(rejected, "Refused accepted a counterfeit SOAP envelope");
    });
}

// Observation only, in no pass case: the same fault when the server answers a SOAP 1.2 Sender fault with HTTP 500.
var (observer, seen) = Generated(12, "/observe/sender-500/Orders");
try
{
    await observer.CancelOrderAsync(404);
    Console.WriteLine("INFO .NET 12 with status 500: no exception");
}
catch (FaultException fault)
{
    Console.WriteLine(
        $"INFO .NET 12 with status 500: {fault.GetType().Name} code {fault.Code.Name} status {seen.Status} "
        + $"reason '{fault.Message}'");
}
catch (Exception error)
{
    Console.WriteLine($"INFO .NET 12 with status 500: {error.GetType().Name} {error.Message}");
}

return failed == 0 ? 0 : 1;

(OrdersPortTypeClient Client, StatusWitness Witness) Generated(int v, string path)
{
    var client = new OrdersPortTypeClient(
        v == 11
            ? OrdersPortTypeClient.EndpointConfiguration.OrdersSoap11
            : OrdersPortTypeClient.EndpointConfiguration.OrdersSoap12,
        root + path);
    var witness = new StatusWitness();
    client.Endpoint.EndpointBehaviors.Add(witness);
    return (client, witness);
}

async Task Case(string name, Func<Task> body)
{
    try
    {
        await body();
        Console.WriteLine($"PASS {name}");
    }
    catch (Exception error)
    {
        failed++;
        Console.WriteLine($"FAIL {name}");
        Console.WriteLine($"  {error.GetType().Name}: {error.Message}");
    }
}

static void Check(bool ok, string what)
{
    if (!ok)
    {
        throw new InvalidOperationException(what.Length > 2000 ? what[..2000] : what);
    }
}

static string Order(string note = "<o:note>hi</o:note>") =>
    "<o:PlaceOrder><o:id>7</o:id><o:ownerId>0f8fad5b-d9cb-469f-a165-70867728950e</o:ownerId>"
    + note
    + "<o:quantity>9223372036854775807</o:quantity><o:total>12345678901234567890.123456789</o:total>"
    + "<o:dueAt>2026-12-31T23:59:59.1234567+02:00</o:dueAt><o:express>true</o:express><o:priority>High</o:priority>"
    + "<o:tags>one</o:tags><o:tags>   </o:tags><o:tags/>"
    + "<o:lines><o:sku>A-1</o:sku><o:count>2</o:count></o:lines><o:lines><o:sku>B-2</o:sku><o:count>1</o:count></o:lines>"
    + "</o:PlaceOrder>";

static string Envelope(int v, string body, string header = "", string prolog = "") =>
    $"{prolog}<s:Envelope xmlns:s=\"{Ns.Soap(v)}\" xmlns:o=\"{Ns.Orders}\" "
    + "xmlns:i=\"http://www.w3.org/2001/XMLSchema-instance\">"
    + (header.Length > 0 ? $"<s:Header>{header}</s:Header>" : "")
    + $"<s:Body>{body}</s:Body></s:Envelope>";

static string Nested(int levels) =>
    string.Concat(Enumerable.Repeat("<o:a>", levels)) + string.Concat(Enumerable.Repeat("</o:a>", levels));

static string Padding(int size) => $"<o:pad>{new string('a', size)}</o:pad>";

async Task<(int Status, string Body)> Send(int v, string message, string operation = "PlaceOrder", bool chunked = false)
{
    using var request = new HttpRequestMessage(HttpMethod.Post, root + "/soap/Orders");
    var action = $"\"urn:probe:orders/{operation}\"";
    var content = new ByteArrayContent(Encoding.UTF8.GetBytes(message));
    content.Headers.TryAddWithoutValidation(
        "Content-Type",
        v == 11 ? "text/xml; charset=utf-8" : $"application/soap+xml; charset=utf-8; action={action}");
    if (v == 11)
    {
        request.Headers.TryAddWithoutValidation("SOAPAction", action);
    }

    request.Content = content;
    request.Headers.TransferEncodingChunked = chunked ? true : null;
    using var response = await http.SendAsync(request);
    return ((int)response.StatusCode, await response.Content.ReadAsStringAsync());
}

async Task<XElement> Placed(int v, string order)
{
    var (status, body) = await Send(v, Envelope(v, order));
    Check(status == 200, $"{status} {body}");
    return XDocument.Parse(body, LoadOptions.PreserveWhitespace)
        .Root!.Element(Ns.Soap(v) + "Body")!.Element(Ns.Orders + "PlaceOrderResponse")!.Element(Ns.Orders + "result")!;
}

static string? Member(XElement result, string name) => result.Element(Ns.Orders + name)?.Value;

async Task Alive(int v)
{
    var result = await Placed(v, Order());
    Check(Member(result, "id") == "7", $"after the refusal: {result}");
}

async Task Refusal(int v, string message)
{
    var (status, body) = await Send(v, message);
    Refused(v, status, body);
    await Alive(v);
}

// SOAP 1.1: HTTP 500 and faultcode Client. SOAP 1.2: HTTP 400 and Sender.
static void Refused(int v, int status, string body, string kind = "")
{
    Check(status == (v == 11 ? 500 : 400), $"status {status}: {body}");
    var envelope = Ns.Soap(v);
    var root = XDocument.Parse(body).Root!;
    Check(root.Name == envelope + "Envelope", body);
    var fault = root.Element(envelope + "Body")!.Element(envelope + "Fault")!;
    var code = v == 11
        ? fault.Element("faultcode")!
        : fault.Element(envelope + "Code")!.Element(envelope + "Value")!;
    var parts = code.Value.Split(':');
    Check(parts.Length == 2 && code.GetNamespaceOfPrefix(parts[0]) == envelope
        && parts[1] == (v == 11 ? "Client" : "Sender"), body);
    var detail = fault.Element(v == 11 ? XName.Get("detail") : envelope + "Detail")!;
    Check(kind.Length == 0 || detail.Element(Ns.Orders + "kind")!.Value == kind, body);
}

internal static class Ns
{
    public static readonly XNamespace Orders = "urn:probe:orders";

    public static XNamespace Soap(int v) =>
        v == 11 ? "http://schemas.xmlsoap.org/soap/envelope/" : "http://www.w3.org/2003/05/soap-envelope";
}

// The HTTP status the generated client got, for the replies it accepts as SOAP at all.
internal sealed class StatusWitness : IEndpointBehavior, IClientMessageInspector
{
    public int Status { get; private set; }

    public void AddBindingParameters(ServiceEndpoint endpoint, BindingParameterCollection bindingParameters)
    {
    }

    public void ApplyClientBehavior(ServiceEndpoint endpoint, ClientRuntime clientRuntime) =>
        clientRuntime.ClientMessageInspectors.Add(this);

    public void ApplyDispatchBehavior(ServiceEndpoint endpoint, EndpointDispatcher endpointDispatcher)
    {
    }

    public void Validate(ServiceEndpoint endpoint)
    {
    }

    public object? BeforeSendRequest(ref Message request, IClientChannel channel) => null;

    public void AfterReceiveReply(ref Message reply, object? correlationState)
    {
        if (reply.Properties.TryGetValue(HttpResponseMessageProperty.Name, out var value)
            && value is HttpResponseMessageProperty http)
        {
            Status = (int)http.StatusCode;
        }
    }
}
