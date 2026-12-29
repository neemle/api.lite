# APIL-226: the Java client of the SOAP probe. wsimport writes the client from Orders.wsdl while the image is built; the
# generated service class is told to read the contract from the running server ("-wsdllocation"), so Metro parses the
# served WSDL again when the client runs.
FROM maven:3-eclipse-temurin-21-alpine

WORKDIR /app
COPY pom.xml ./
RUN mvn -B -q org.apache.maven.plugins:maven-dependency-plugin:3.8.1:copy-dependencies -DoutputDirectory=/app/lib \
 && cd /app/lib && sha256sum *.jar

COPY Orders.wsdl ./
# Without "-extension" first, for the record: what a user sees who does not know that SOAP 1.2 is an extension to JAX-WS.
RUN mkdir -p /tmp/plain \
 && sha256sum Orders.wsdl \
 && { java -cp '/app/lib/*' com.sun.tools.ws.WsImport -Xnocompile -s /tmp/plain -p probe.plain Orders.wsdl \
        && echo "INFO wsimport without -extension: exit 0" || echo "INFO wsimport without -extension: failed"; } \
 && find /tmp/plain -name '*.java' | sort && (grep -h 'getOrdersSoap' /tmp/plain/probe/plain/*.java || true)

RUN mkdir -p gen classes \
 && java -cp '/app/lib/*' com.sun.tools.ws.WsImport -extension -Xnocompile -s gen -p probe.orders \
      -wsdllocation 'http://server:8080/soap/Orders?wsdl' Orders.wsdl \
 && find gen -name '*.java' | sort && cat gen/probe/orders/*.java

COPY Main.java ./
RUN javac -encoding UTF-8 -cp '/app/lib/*' -d classes Main.java $(find gen -name '*.java')

USER 1654
ENTRYPOINT ["java", "-Dfile.encoding=UTF-8", "-Dstdout.encoding=UTF-8", "-cp", "/app/classes:/app/lib/*", "Main"]
