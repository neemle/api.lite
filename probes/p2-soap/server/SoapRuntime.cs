// APIL-226: what the runtime would hold, one copy for every service: the bounded body read, the reader over XmlReader
// with its own depth count, the envelope, the faults and the writer. No XmlSerializer, no CoreWCF, no reflection.
using System.Security;
using System.Text;
using System.Xml;
using Microsoft.Net.Http.Headers;

namespace Probe;

internal static class SoapLimits
{
    public const int MaxBodyBytes = 64 * 1024;
    public const int MaxDepth = 32;
}

internal static class SoapNames
{
    public const string Envelope11 = "http://schemas.xmlsoap.org/soap/envelope/";
    public const string Envelope12 = "http://www.w3.org/2003/05/soap-envelope";
    public const string Instance = "http://www.w3.org/2001/XMLSchema-instance";
}

internal enum SoapFaultCode
{
    Sender,
    VersionMismatch,
    MustUnderstand,
    Receiver,
}

internal sealed class SoapFault(SoapFaultCode code, string kind, string reason) : Exception(reason)
{
    public SoapFaultCode Code { get; } = code;

    public string Kind { get; } = kind;

    public static SoapFault BadData(string reason) => new(SoapFaultCode.Sender, "Validation", reason);
}

// One service, as the generator would hand it to the runtime.
internal sealed record SoapService(
    string Namespace,
    string Wsdl,
    Func<string, string> ActionOf,
    Func<SoapReader, string, Action<XmlWriter>> Call);

internal static class SoapEndpoint
{
    public static async Task HandleAsync(HttpContext context, SoapService service, int senderFaultStatus)
    {
        var request = context.Request;
        if (HttpMethods.IsGet(request.Method))
        {
            if (!request.Query.ContainsKey("wsdl"))
            {
                context.Response.StatusCode = StatusCodes.Status405MethodNotAllowed;
                return;
            }

            var location = SecurityElement.Escape($"{request.Scheme}://{request.Host.Value}{request.Path.Value}");
            var text = service.Wsdl.Replace("{location}", location, StringComparison.Ordinal) + "\n";
            context.Response.ContentType = "text/xml; charset=utf-8";
            await context.Response.WriteAsync(text, context.RequestAborted);
            return;
        }

        var media = MediaTypeHeaderValue.TryParse(request.ContentType, out var type) ? type : null;
        var soap12 = string.Equals(media?.MediaType.Value, "application/soap+xml", StringComparison.OrdinalIgnoreCase);
        if (media is null
            || (!soap12 && !string.Equals(media.MediaType.Value, "text/xml", StringComparison.OrdinalIgnoreCase)))
        {
            context.Response.StatusCode = StatusCodes.Status415UnsupportedMediaType;
            return;
        }

        var action = soap12
            ? HeaderUtilities.RemoveQuotes(
                media.Parameters.FirstOrDefault(p => p.Name.Equals("action", StringComparison.OrdinalIgnoreCase))?.Value
                ?? default).Value ?? ""
            : HeaderUtilities.RemoveQuotes(request.Headers["SOAPAction"].ToString()).Value ?? "";

        var (body, length) = await ReadBoundedAsync(request, context.RequestAborted);
        if (body is null)
        {
            context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
            Log(request, soap12, "(not read)", action, 413, "too large");
            return;
        }

        var operation = "(none)";
        var version = soap12;
        Action<XmlWriter> content;
        var status = StatusCodes.Status200OK;
        var note = "ok";
        try
        {
            using var reader = new SoapReader(body, length);
            version = reader.ReadRoot();
            reader.EnterBody();
            if (!reader.NextElement())
            {
                throw SoapFault.BadData("The SOAP body is empty.");
            }

            operation = reader.LocalName;
            if (reader.NamespaceUri != service.Namespace || service.ActionOf(operation) is not { Length: > 0 } expected)
            {
                throw new SoapFault(SoapFaultCode.Sender, "UnknownOperation", "Unknown operation.");
            }

            if (action.Length > 0 && action != expected)
            {
                throw SoapFault.BadData("The SOAP action names another operation.");
            }

            // The call decodes the operation element, checks that the message ends well and only then runs the action.
            content = service.Call(reader, operation);
        }
        catch (Exception error)
        {
            var fault = error switch
            {
                SoapFault known => known,
                // XmlReader's own refusals: not well formed, a DTD, an encoding it cannot read.
                XmlException or ArgumentException =>
                    SoapFault.BadData("The message is not a well-formed SOAP document."),
                _ => new SoapFault(SoapFaultCode.Receiver, "Internal", "An unexpected error occurred."),
            };
            if (fault.Code == SoapFaultCode.Receiver)
            {
                Console.WriteLine($"soap unexpected {error.GetType().Name}: {error.Message}");
            }

            content = writer => WriteFault(writer, version, service.Namespace, fault);
            status = !version ? StatusCodes.Status500InternalServerError
                : fault.Code == SoapFaultCode.Sender ? senderFaultStatus
                : StatusCodes.Status500InternalServerError;
            note = $"{fault.Code}: {fault.Message}";
        }

        var response = Write(version, content);
        Log(request, version, operation, action, status, note);
        context.Response.StatusCode = status;
        context.Response.ContentType = version ? "application/soap+xml; charset=utf-8" : "text/xml; charset=utf-8";
        context.Response.ContentLength = response.Length;
        await context.Response.Body.WriteAsync(response, context.RequestAborted);
    }

    // Null when the body is above the limit, whether or not the request states its length.
    private static async Task<(byte[]? Body, int Length)> ReadBoundedAsync(HttpRequest request, CancellationToken stop)
    {
        if (request.ContentLength > SoapLimits.MaxBodyBytes)
        {
            return (null, 0);
        }

        var buffer = new byte[SoapLimits.MaxBodyBytes + 1];
        var total = 0;
        int read;
        while (total < buffer.Length && (read = await request.Body.ReadAsync(buffer.AsMemory(total), stop)) > 0)
        {
            total += read;
        }

        return total > SoapLimits.MaxBodyBytes ? (null, 0) : (buffer, total);
    }

    private static void Log(HttpRequest request, bool soap12, string operation, string action, int status, string note) =>
        Console.WriteLine(
            $"soap {(soap12 ? "1.2" : "1.1")} {operation} {status} {note} | path={request.Path} "
            + $"content-type={request.ContentType} action={action} agent={request.Headers.UserAgent}");

    private static byte[] Write(bool soap12, Action<XmlWriter> content)
    {
        var envelope = soap12 ? SoapNames.Envelope12 : SoapNames.Envelope11;
        var buffer = new MemoryStream();
        var settings = new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            // A carriage return in a value must reach the client as one: written as &#xD;, a parser keeps it.
            NewLineHandling = NewLineHandling.Entitize,
        };
        using (var writer = XmlWriter.Create(buffer, settings))
        {
            writer.WriteStartElement("soap", "Envelope", envelope);
            writer.WriteStartElement("soap", "Body", envelope);
            content(writer);
            writer.WriteEndElement();
            writer.WriteEndElement();
        }

        return buffer.ToArray();
    }

    private static void WriteFault(XmlWriter writer, bool soap12, string serviceNamespace, SoapFault fault)
    {
        var envelope = soap12 ? SoapNames.Envelope12 : SoapNames.Envelope11;
        var code = fault.Code switch
        {
            SoapFaultCode.Sender => soap12 ? "Sender" : "Client",
            SoapFaultCode.VersionMismatch => "VersionMismatch",
            SoapFaultCode.MustUnderstand => "MustUnderstand",
            _ => soap12 ? "Receiver" : "Server",
        };
        writer.WriteStartElement("soap", "Fault", envelope);
        if (soap12)
        {
            writer.WriteStartElement("soap", "Code", envelope);
            writer.WriteStartElement("soap", "Value", envelope);
            writer.WriteQualifiedName(code, envelope);
            writer.WriteEndElement();
            writer.WriteEndElement();
            writer.WriteStartElement("soap", "Reason", envelope);
            writer.WriteStartElement("soap", "Text", envelope);
            writer.WriteAttributeString("xml", "lang", null, "en");
            writer.WriteString(fault.Message);
            writer.WriteEndElement();
            writer.WriteEndElement();
            writer.WriteStartElement("soap", "Detail", envelope);
        }
        else
        {
            writer.WriteStartElement("faultcode");
            writer.WriteQualifiedName(code, envelope);
            writer.WriteEndElement();
            writer.WriteElementString("faultstring", fault.Message);
        }

        // SOAP 1.1 section 4.4: "detail" is for errors of the body and must be absent for a header or envelope one.
        var headerFault = fault.Code is SoapFaultCode.MustUnderstand or SoapFaultCode.VersionMismatch;
        if (!soap12 && !headerFault)
        {
            writer.WriteStartElement("detail");
        }

        if (soap12 || !headerFault)
        {
            writer.WriteElementString("kind", serviceNamespace, fault.Kind);
            writer.WriteEndElement();
        }

        writer.WriteEndElement();
    }
}

// The only way the codec sees the document. Every node, skipped ones too, passes through Read, so the depth count and
// the refusal of processing instructions cannot be stepped around.
internal sealed class SoapReader : IDisposable
{
    private readonly XmlReader xml;

    public SoapReader(byte[] body, int length) =>
        xml = XmlReader.Create(new MemoryStream(body, 0, length, writable: false), new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            IgnoreComments = true,
            IgnoreProcessingInstructions = false,
            IgnoreWhitespace = false,
        });

    public string LocalName => xml.LocalName;

    public string NamespaceUri => xml.NamespaceURI;

    public bool IsEmpty => xml.IsEmptyElement;

    public bool IsNil => xml.GetAttribute("nil", SoapNames.Instance)?.Trim() switch
    {
        null or "false" or "0" => false,
        "true" or "1" => true,
        _ => throw SoapFault.BadData("The value of 'nil' cannot be read."),
    };

    public void Dispose() => xml.Dispose();

    // Reads up to the root element; true for SOAP 1.2, false for SOAP 1.1.
    public bool ReadRoot()
    {
        while (Read())
        {
            if (xml.NodeType != XmlNodeType.Element)
            {
                continue;
            }

            if (xml.LocalName != "Envelope")
            {
                break;
            }

            return xml.NamespaceURI switch
            {
                SoapNames.Envelope11 => false,
                SoapNames.Envelope12 => true,
                _ => throw new SoapFault(SoapFaultCode.VersionMismatch, "Validation", "Unknown SOAP version."),
            };
        }

        throw SoapFault.BadData("The message is not a SOAP envelope.");
    }

    // From the Envelope start tag to inside Body. No header block is understood: one that says it must be is refused.
    public void EnterBody()
    {
        var envelope = xml.NamespaceURI;
        if (xml.IsEmptyElement || !NextElement())
        {
            throw SoapFault.BadData("The SOAP envelope has no body.");
        }

        if (xml.LocalName == "Header" && xml.NamespaceURI == envelope)
        {
            var headerEmpty = xml.IsEmptyElement;
            while (!headerEmpty && NextElement())
            {
                if (MustBeUnderstood(envelope))
                {
                    throw new SoapFault(
                        SoapFaultCode.MustUnderstand, "Validation", "A header that must be understood is unknown.");
                }

                Skip();
            }

            if (!NextElement())
            {
                throw SoapFault.BadData("The SOAP envelope has no body.");
            }
        }

        if (xml.LocalName != "Body" || xml.NamespaceURI != envelope || xml.IsEmptyElement)
        {
            throw SoapFault.BadData("The SOAP envelope has no body.");
        }
    }

    // After the operation element: nothing else in Body, nothing after it, and the document ends well.
    public void Finish()
    {
        if (NextElement())
        {
            throw SoapFault.BadData("The SOAP body holds more than one element.");
        }

        if (NextElement())
        {
            throw SoapFault.BadData("An element follows the SOAP body.");
        }

        while (Read())
        {
        }
    }

    // The next child element of the element being read; false at that element's end tag. Not for an empty element.
    public bool NextElement()
    {
        while (Read())
        {
            switch (xml.NodeType)
            {
                case XmlNodeType.Element:
                    return true;
                case XmlNodeType.EndElement:
                    return false;
                case XmlNodeType.Text or XmlNodeType.CDATA:
                    throw SoapFault.BadData("Text is not allowed between elements.");
            }
        }

        throw SoapFault.BadData("The message ends too early.");
    }

    // The text of the element the reader is on; leaves the reader on its end tag.
    public string Text()
    {
        if (xml.IsEmptyElement)
        {
            return "";
        }

        var text = new StringBuilder();
        while (Read())
        {
            switch (xml.NodeType)
            {
                case XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace
                    or XmlNodeType.SignificantWhitespace:
                    text.Append(xml.Value);
                    break;
                case XmlNodeType.EndElement:
                    return text.ToString();
                default:
                    throw SoapFault.BadData("An element is not allowed inside a value.");
            }
        }

        throw SoapFault.BadData("The message ends too early.");
    }

    // A header block for this receiver (no actor or role, "next", or in 1.2 "ultimateReceiver") that says it must be
    // understood.
    private bool MustBeUnderstood(string envelope)
    {
        if (xml.GetAttribute("mustUnderstand", envelope) is not ("1" or "true"))
        {
            return false;
        }

        return envelope == SoapNames.Envelope12
            ? xml.GetAttribute("role", envelope) is null or ""
                or "http://www.w3.org/2003/05/soap-envelope/role/next"
                or "http://www.w3.org/2003/05/soap-envelope/role/ultimateReceiver"
            : xml.GetAttribute("actor", envelope) is null or "" or "http://schemas.xmlsoap.org/soap/actor/next";
    }

    private void Skip()
    {
        if (xml.IsEmptyElement)
        {
            return;
        }

        var depth = xml.Depth;
        while (Read())
        {
            if (xml.NodeType == XmlNodeType.EndElement && xml.Depth == depth)
            {
                return;
            }
        }
    }

    private bool Read()
    {
        if (!xml.Read())
        {
            return false;
        }

        if (xml.Depth > SoapLimits.MaxDepth)
        {
            throw SoapFault.BadData("The message is nested too deeply.");
        }

        if (xml.NodeType == XmlNodeType.ProcessingInstruction)
        {
            throw SoapFault.BadData("A processing instruction is not allowed.");
        }

        return true;
    }
}
