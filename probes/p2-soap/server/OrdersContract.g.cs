// APIL-226: the contract text as the generator would write it, a constant. {location} is filled from the request. Byte
// for byte the Orders.wsdl of both client folders once filled in; the case "served-wsdl" compares them.
#nullable enable

namespace Probe;

internal static class OrdersContract
{
    public const string Wsdl = """
<?xml version="1.0" encoding="utf-8"?>
<wsdl:definitions name="Orders" targetNamespace="urn:probe:orders"
    xmlns:wsdl="http://schemas.xmlsoap.org/wsdl/"
    xmlns:soap="http://schemas.xmlsoap.org/wsdl/soap/"
    xmlns:soap12="http://schemas.xmlsoap.org/wsdl/soap12/"
    xmlns:xs="http://www.w3.org/2001/XMLSchema"
    xmlns:tns="urn:probe:orders">
  <wsdl:types>
    <xs:schema targetNamespace="urn:probe:orders" elementFormDefault="qualified">
      <xs:simpleType name="guid">
        <xs:restriction base="xs:string">
          <xs:pattern value="[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}"/>
        </xs:restriction>
      </xs:simpleType>
      <xs:simpleType name="Priority">
        <xs:restriction base="xs:string">
          <xs:enumeration value="Low"/>
          <xs:enumeration value="Normal"/>
          <xs:enumeration value="High"/>
        </xs:restriction>
      </xs:simpleType>
      <xs:complexType name="Line">
        <xs:sequence>
          <xs:element name="sku">
            <xs:simpleType>
              <xs:restriction base="xs:string">
                <xs:maxLength value="20"/>
              </xs:restriction>
            </xs:simpleType>
          </xs:element>
          <xs:element name="count">
            <xs:simpleType>
              <xs:restriction base="xs:int">
                <xs:minInclusive value="1"/>
              </xs:restriction>
            </xs:simpleType>
          </xs:element>
        </xs:sequence>
      </xs:complexType>
      <xs:complexType name="OrderView">
        <xs:sequence>
          <xs:element name="id" type="xs:int"/>
          <xs:element name="ownerId" type="tns:guid"/>
          <xs:element name="noteState" type="xs:string"/>
          <xs:element name="note" type="xs:string" minOccurs="0" nillable="true"/>
          <xs:element name="quantity" type="xs:long" minOccurs="0" nillable="true"/>
          <xs:element name="total" type="xs:decimal"/>
          <xs:element name="dueAt" type="xs:dateTime"/>
          <xs:element name="express" type="xs:boolean"/>
          <xs:element name="priority" type="tns:Priority"/>
          <xs:element name="tags" type="xs:string" minOccurs="0" maxOccurs="unbounded"/>
          <xs:element name="lines" type="tns:Line" minOccurs="0" maxOccurs="unbounded"/>
        </xs:sequence>
      </xs:complexType>
      <xs:element name="PlaceOrder">
        <xs:complexType>
          <xs:sequence>
            <xs:element name="id">
              <xs:simpleType>
                <xs:restriction base="xs:int">
                  <xs:minInclusive value="1"/>
                </xs:restriction>
              </xs:simpleType>
            </xs:element>
            <xs:element name="ownerId" type="tns:guid"/>
            <xs:element name="note" type="xs:string" minOccurs="0" nillable="true"/>
            <xs:element name="quantity" type="xs:long" minOccurs="0" nillable="true"/>
            <xs:element name="total" type="xs:decimal"/>
            <xs:element name="dueAt" type="xs:dateTime"/>
            <xs:element name="express" type="xs:boolean"/>
            <xs:element name="priority" type="tns:Priority"/>
            <xs:element name="tags" type="xs:string" minOccurs="0" maxOccurs="unbounded"/>
            <xs:element name="lines" type="tns:Line" minOccurs="0" maxOccurs="unbounded"/>
          </xs:sequence>
        </xs:complexType>
      </xs:element>
      <xs:element name="PlaceOrderResponse">
        <xs:complexType>
          <xs:sequence>
            <xs:element name="result" type="tns:OrderView"/>
          </xs:sequence>
        </xs:complexType>
      </xs:element>
      <xs:element name="CancelOrder">
        <xs:complexType>
          <xs:sequence>
            <xs:element name="id" type="xs:int"/>
          </xs:sequence>
        </xs:complexType>
      </xs:element>
      <xs:element name="CancelOrderResponse">
        <xs:complexType>
          <xs:sequence>
            <xs:element name="result" type="xs:boolean"/>
          </xs:sequence>
        </xs:complexType>
      </xs:element>
    </xs:schema>
  </wsdl:types>
  <wsdl:message name="PlaceOrderInput">
    <wsdl:part name="parameters" element="tns:PlaceOrder"/>
  </wsdl:message>
  <wsdl:message name="PlaceOrderOutput">
    <wsdl:part name="parameters" element="tns:PlaceOrderResponse"/>
  </wsdl:message>
  <wsdl:message name="CancelOrderInput">
    <wsdl:part name="parameters" element="tns:CancelOrder"/>
  </wsdl:message>
  <wsdl:message name="CancelOrderOutput">
    <wsdl:part name="parameters" element="tns:CancelOrderResponse"/>
  </wsdl:message>
  <wsdl:portType name="OrdersPortType">
    <wsdl:operation name="PlaceOrder">
      <wsdl:input message="tns:PlaceOrderInput"/>
      <wsdl:output message="tns:PlaceOrderOutput"/>
    </wsdl:operation>
    <wsdl:operation name="CancelOrder">
      <wsdl:input message="tns:CancelOrderInput"/>
      <wsdl:output message="tns:CancelOrderOutput"/>
    </wsdl:operation>
  </wsdl:portType>
  <wsdl:binding name="OrdersSoap11" type="tns:OrdersPortType">
    <soap:binding transport="http://schemas.xmlsoap.org/soap/http" style="document"/>
    <wsdl:operation name="PlaceOrder">
      <soap:operation soapAction="urn:probe:orders/PlaceOrder" style="document"/>
      <wsdl:input><soap:body use="literal"/></wsdl:input>
      <wsdl:output><soap:body use="literal"/></wsdl:output>
    </wsdl:operation>
    <wsdl:operation name="CancelOrder">
      <soap:operation soapAction="urn:probe:orders/CancelOrder" style="document"/>
      <wsdl:input><soap:body use="literal"/></wsdl:input>
      <wsdl:output><soap:body use="literal"/></wsdl:output>
    </wsdl:operation>
  </wsdl:binding>
  <wsdl:binding name="OrdersSoap12" type="tns:OrdersPortType">
    <soap12:binding transport="http://schemas.xmlsoap.org/soap/http" style="document"/>
    <wsdl:operation name="PlaceOrder">
      <soap12:operation soapAction="urn:probe:orders/PlaceOrder" style="document"/>
      <wsdl:input><soap12:body use="literal"/></wsdl:input>
      <wsdl:output><soap12:body use="literal"/></wsdl:output>
    </wsdl:operation>
    <wsdl:operation name="CancelOrder">
      <soap12:operation soapAction="urn:probe:orders/CancelOrder" style="document"/>
      <wsdl:input><soap12:body use="literal"/></wsdl:input>
      <wsdl:output><soap12:body use="literal"/></wsdl:output>
    </wsdl:operation>
  </wsdl:binding>
  <wsdl:service name="Orders">
    <wsdl:port name="OrdersSoap11" binding="tns:OrdersSoap11">
      <soap:address location="{location}"/>
    </wsdl:port>
    <wsdl:port name="OrdersSoap12" binding="tns:OrdersSoap12">
      <soap12:address location="{location}"/>
    </wsdl:port>
  </wsdl:service>
</wsdl:definitions>
""";
}
