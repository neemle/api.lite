// APIL-226: the Java client of the SOAP probe: the classes wsimport wrote, unchanged, and the served WSDL read again by
// Metro when the service object is made. One PASS or FAIL line per case.
import jakarta.xml.bind.JAXBElement;
import jakarta.xml.ws.BindingProvider;
import jakarta.xml.ws.handler.MessageContext;
import jakarta.xml.ws.soap.SOAPFaultException;
import java.math.BigDecimal;
import java.net.URI;
import java.net.http.HttpClient;
import java.net.http.HttpRequest;
import java.net.http.HttpResponse;
import java.nio.file.Files;
import java.nio.file.Path;
import java.util.Arrays;
import java.util.List;
import javax.xml.datatype.DatatypeFactory;
import probe.orders.Line;
import probe.orders.ObjectFactory;
import probe.orders.OrderView;
import probe.orders.Orders;
import probe.orders.OrdersPortType;
import probe.orders.Priority;

public final class Main {
    private static final String OWNER = "0f8fad5b-d9cb-469f-a165-70867728950e";
    private static final String NOTE = "  a & <b>\r\n\t\u0442\u0435\u0441\u0442 \ud835\udd38 ";
    private static final String DUE = "2026-12-31T23:59:59.1234567+02:00";
    private static int failed;

    private interface Body {
        void run() throws Exception;
    }

    public static void main(String[] args) throws Exception {
        run("served-wsdl", () -> {
            var request = HttpRequest.newBuilder(URI.create("http://server:8080/soap/Orders?wsdl")).build();
            var served = HttpClient.newHttpClient().send(request, HttpResponse.BodyHandlers.ofByteArray()).body();
            check(Arrays.equals(served, Files.readAllBytes(Path.of("/app/Orders.wsdl"))), "served " + served.length);
        });

        for (int v : new int[] {11, 12}) {
            run("gen-echo-" + v, () -> echo(v));
            run("gen-fault-" + v, () -> fault(v));
        }

        System.exit(failed == 0 ? 0 : 1);
    }

    private static OrdersPortType port(int v) {
        var service = new Orders();
        return v == 11 ? service.getOrdersSoap11() : service.getOrdersSoap12();
    }

    private static void echo(int v) throws Exception {
        var port = port(v);
        var make = new ObjectFactory();
        var due = DatatypeFactory.newInstance().newXMLGregorianCalendar(DUE);
        var first = line("A-1", 2);
        var second = line("B-2", 1);
        var total = new BigDecimal("12345678901234567890.123456789");

        OrderView view = port.placeOrder(7, OWNER, make.createPlaceOrderNote(NOTE),
            make.createPlaceOrderQuantity(Long.MAX_VALUE), total, due, true, Priority.HIGH,
            List.of("one", "   ", ""), List.of(first, second));
        status(port, 200);
        check(view.getId() == 7 && OWNER.equals(view.getOwnerId()), "id or ownerId");
        check("value".equals(view.getNoteState()) && NOTE.equals(view.getNote().getValue()),
            "note " + view.getNoteState() + " '" + view.getNote().getValue() + "'");
        check(view.getQuantity().getValue() == Long.MAX_VALUE, "quantity " + view.getQuantity().getValue());
        check(total.equals(view.getTotal()), "total " + view.getTotal());
        check(DUE.equals(view.getDueAt().toXMLFormat()), "dueAt " + view.getDueAt().toXMLFormat());
        check(view.isExpress() && view.getPriority() == Priority.HIGH, "express or priority");
        check(view.getTags().equals(List.of("one", "   ", "")), "tags " + view.getTags());
        check(view.getLines().size() == 2 && "B-2".equals(view.getLines().get(1).getSku()), "lines");

        // The three states of an optional and nillable member, as this generator lets a caller say them.
        OrderView absent = port.placeOrder(7, OWNER, null, null, total, due, false, Priority.LOW,
            List.of(), List.of());
        check("absent".equals(absent.getNoteState()) && absent.getNote() == null, "absent " + absent.getNoteState());
        OrderView nil = port.placeOrder(7, OWNER, make.createPlaceOrderNote(null), make.createPlaceOrderQuantity(null),
            total, due, false, Priority.NORMAL, List.of(), List.of());
        check("null".equals(nil.getNoteState()) && nil.getNote().isNil(), "null " + nil.getNoteState());
        System.out.println("INFO Java " + v + " sent absent, null and a value and read each back");
    }

    private static void fault(int v) throws Exception {
        var port = port(v);
        try {
            port.cancelOrder(404);
            throw new AssertionError("no fault was raised");
        } catch (SOAPFaultException error) {
            var fault = error.getFault();
            var code = fault.getFaultCodeAsQName().getLocalPart();
            var kind = fault.hasDetail() ? fault.getDetail().getFirstChild().getTextContent() : "";
            System.out.println("INFO Java " + v + " fault: " + error.getClass().getSimpleName() + " code " + code
                + " status " + responseCode(port) + " reason '" + fault.getFaultString() + "' detail kind '" + kind
                + "'");
            check(code.equals(v == 11 ? "Client" : "Sender"), "code " + code);
            status(port, v == 11 ? 500 : 400);
            check("Order not found.".equals(fault.getFaultString()) && "NotFound".equals(kind), "reason or detail");
        }

        check(port.cancelOrder(1), "the call after the fault");
    }

    private static Object responseCode(OrdersPortType port) {
        var context = ((BindingProvider) port).getResponseContext();
        return context == null ? null : context.get(MessageContext.HTTP_RESPONSE_CODE);
    }

    private static void status(OrdersPortType port, int expected) {
        var code = responseCode(port);
        check(Integer.valueOf(expected).equals(code), "status " + code);
    }

    private static Line line(String sku, int count) {
        var line = new Line();
        line.setSku(sku);
        line.setCount(count);
        return line;
    }

    private static void check(boolean ok, String what) {
        if (!ok) {
            throw new AssertionError(what);
        }
    }

    private static void run(String name, Body body) {
        try {
            body.run();
            System.out.println("PASS " + name);
        } catch (Throwable error) {
            failed++;
            System.out.println("FAIL " + name);
            System.out.println("  " + error.getClass().getSimpleName() + ": " + error.getMessage());
        }
    }
}
