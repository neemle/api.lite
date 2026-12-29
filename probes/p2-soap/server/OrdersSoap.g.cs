// APIL-226: what the generator would write for two actions of one controller: the decoder of each request element, the
// call and the encoder of each response element. Values are read with XmlConvert, names are matched one by one.
#nullable enable

using System.Xml;

namespace Probe;

internal sealed record OrderLine(string Sku, int Count);

internal sealed record PlaceOrderArgs(
    int Id,
    Guid OwnerId,
    string NoteState,
    string? Note,
    long? Quantity,
    decimal Total,
    DateTimeOffset DueAt,
    bool Express,
    string Priority,
    List<string> Tags,
    List<OrderLine> Lines);

internal static class OrdersSoap
{
    private const string Ns = "urn:probe:orders";

    public static readonly SoapService Service = new(Ns, OrdersContract.Wsdl, ActionOf, Call);

    private static string ActionOf(string operation) => operation switch
    {
        "PlaceOrder" => Ns + "/PlaceOrder",
        "CancelOrder" => Ns + "/CancelOrder",
        _ => "",
    };

    private static Action<XmlWriter> Call(SoapReader reader, string operation)
    {
        if (operation == "PlaceOrder")
        {
            var args = DecodePlaceOrder(reader);
            reader.Finish();
            return writer => EncodePlaceOrder(writer, args);
        }

        var id = DecodeCancelOrder(reader);
        reader.Finish();

        // The action: order 404 does not exist, as an Outcome.NotFound would say.
        if (id == 404)
        {
            throw new SoapFault(SoapFaultCode.Sender, "NotFound", "Order not found.");
        }

        return writer =>
        {
            writer.WriteStartElement("CancelOrderResponse", Ns);
            writer.WriteElementString("result", Ns, "true");
            writer.WriteEndElement();
        };
    }

    private static int DecodeCancelOrder(SoapReader reader)
    {
        int? id = null;
        var empty = reader.IsEmpty;
        while (!empty && reader.NextElement())
        {
            if (Member(reader) == "id" && id is null)
            {
                id = Int32(reader, "id");
            }
            else
            {
                throw Unexpected(reader);
            }
        }

        return id ?? throw Missing("id");
    }

    private static PlaceOrderArgs DecodePlaceOrder(SoapReader reader)
    {
        int? id = null;
        Guid? ownerId = null;
        var noteState = "absent";
        string? note = null;
        var quantitySeen = false;
        long? quantity = null;
        decimal? total = null;
        DateTimeOffset? dueAt = null;
        bool? express = null;
        string? priority = null;
        var tags = new List<string>();
        var lines = new List<OrderLine>();

        var empty = reader.IsEmpty;
        while (!empty && reader.NextElement())
        {
            switch (Member(reader))
            {
                case "id" when id is null:
                    id = Int32(reader, "id");
                    break;
                case "ownerId" when ownerId is null:
                    ownerId = Guid.TryParseExact(Value(reader, "ownerId"), "D", out var owner)
                        ? owner
                        : throw Unreadable("ownerId");
                    break;
                case "note" when noteState == "absent":
                    if (reader.IsNil)
                    {
                        Nil(reader, "note");
                        noteState = "null";
                    }
                    else
                    {
                        note = reader.Text();
                        noteState = "value";
                    }

                    break;
                case "quantity" when !quantitySeen:
                    quantitySeen = true;
                    if (reader.IsNil)
                    {
                        Nil(reader, "quantity");
                    }
                    else
                    {
                        quantity = Parse(Value(reader, "quantity"), "quantity", XmlConvert.ToInt64);
                    }

                    break;
                case "total" when total is null:
                    total = Parse(Value(reader, "total"), "total", XmlConvert.ToDecimal);
                    break;
                case "dueAt" when dueAt is null:
                    dueAt = Parse(Value(reader, "dueAt"), "dueAt", XmlConvert.ToDateTimeOffset);
                    break;
                case "express" when express is null:
                    express = Parse(Value(reader, "express"), "express", XmlConvert.ToBoolean);
                    break;
                case "priority" when priority is null:
                    priority = Value(reader, "priority");
                    if (priority is not ("Low" or "Normal" or "High"))
                    {
                        throw Unreadable("priority");
                    }

                    break;
                case "tags":
                    tags.Add(Value(reader, "tags"));
                    break;
                case "lines":
                    lines.Add(DecodeLine(reader));
                    break;
                default:
                    throw Unexpected(reader);
            }
        }

        var args = new PlaceOrderArgs(
            id ?? throw Missing("id"),
            ownerId ?? throw Missing("ownerId"),
            noteState,
            note,
            quantity,
            total ?? throw Missing("total"),
            dueAt ?? throw Missing("dueAt"),
            express ?? throw Missing("express"),
            priority ?? throw Missing("priority"),
            tags,
            lines);
        return args.Id >= 1 ? args : throw SoapFault.BadData("'id' must be at least 1.");
    }

    private static OrderLine DecodeLine(SoapReader reader)
    {
        string? sku = null;
        int? count = null;
        if (reader.IsNil)
        {
            throw SoapFault.BadData("'lines' must not be null.");
        }

        var empty = reader.IsEmpty;
        while (!empty && reader.NextElement())
        {
            switch (Member(reader))
            {
                case "sku" when sku is null:
                    sku = Value(reader, "sku");
                    break;
                case "count" when count is null:
                    count = Int32(reader, "count");
                    break;
                default:
                    throw Unexpected(reader);
            }
        }

        var line = new OrderLine(sku ?? throw Missing("sku"), count ?? throw Missing("count"));
        // xs:maxLength counts characters, not UTF-16 code units.
        return line.Sku.EnumerateRunes().Count() <= 20 && line.Count >= 1 ? line : throw SoapFault.BadData("A line is not valid.");
    }

    private static void EncodePlaceOrder(XmlWriter writer, PlaceOrderArgs order)
    {
        writer.WriteStartElement("PlaceOrderResponse", Ns);
        writer.WriteStartElement("result", Ns);
        writer.WriteElementString("id", Ns, XmlConvert.ToString(order.Id));
        writer.WriteElementString("ownerId", Ns, order.OwnerId.ToString("D"));
        writer.WriteElementString("noteState", Ns, order.NoteState);
        if (order.NoteState == "value")
        {
            writer.WriteElementString("note", Ns, order.Note);
        }
        else if (order.NoteState == "null")
        {
            WriteNil(writer, "note");
        }

        if (order.Quantity is { } quantity)
        {
            writer.WriteElementString("quantity", Ns, XmlConvert.ToString(quantity));
        }
        else
        {
            WriteNil(writer, "quantity");
        }

        writer.WriteElementString("total", Ns, XmlConvert.ToString(order.Total));
        writer.WriteElementString("dueAt", Ns, XmlConvert.ToString(order.DueAt));
        writer.WriteElementString("express", Ns, XmlConvert.ToString(order.Express));
        writer.WriteElementString("priority", Ns, order.Priority);
        foreach (var tag in order.Tags)
        {
            writer.WriteElementString("tags", Ns, tag);
        }

        foreach (var line in order.Lines)
        {
            writer.WriteStartElement("lines", Ns);
            writer.WriteElementString("sku", Ns, line.Sku);
            writer.WriteElementString("count", Ns, XmlConvert.ToString(line.Count));
            writer.WriteEndElement();
        }

        writer.WriteEndElement();
        writer.WriteEndElement();
    }

    private static void WriteNil(XmlWriter writer, string name)
    {
        writer.WriteStartElement(name, Ns);
        writer.WriteAttributeString("nil", SoapNames.Instance, "true");
        writer.WriteEndElement();
    }

    // The member name of a child element; an element of another namespace is no member.
    private static string Member(SoapReader reader) => reader.NamespaceUri == Ns ? reader.LocalName : "";

    private static string Value(SoapReader reader, string name) =>
        reader.IsNil ? throw SoapFault.BadData($"'{name}' must not be null.") : reader.Text();

    private static int Int32(SoapReader reader, string name) => Parse(Value(reader, name), name, XmlConvert.ToInt32);

    private static T Parse<T>(string text, string name, Func<string, T> read)
    {
        try
        {
            return read(text);
        }
        catch (Exception error) when (error is FormatException or OverflowException or ArgumentException)
        {
            throw Unreadable(name);
        }
    }

    // A nil element is empty.
    private static void Nil(SoapReader reader, string name)
    {
        if (reader.Text().Length != 0)
        {
            throw Unreadable(name);
        }
    }

    private static SoapFault Missing(string name) => SoapFault.BadData($"'{name}' is required.");

    private static SoapFault Unreadable(string name) => SoapFault.BadData($"The value of '{name}' cannot be read.");

    private static SoapFault Unexpected(SoapReader reader) =>
        SoapFault.BadData($"The element '{reader.LocalName}' is not expected here, or is repeated.");
}
