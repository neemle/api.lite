# Proposed by the APIL-225 attack review, FULL pass, round 1. The source below is as proposed.
import os
import unittest

import grpc
import probe_pb2
import probe_pb2_grpc


class TimestampPrecisionTest(unittest.TestCase):
    def test_echo_preserves_nanoseconds(self):
        host = os.environ.get("SERVER_HOST", "server")
        with grpc.insecure_channel(f"{host}:8080") as channel:
            stub = probe_pb2_grpc.ProbeStub(channel)
            request = probe_pb2.Sample(name="precision")
            request.at.seconds = 1
            request.at.nanos = 1

            reply = stub.Echo(request, timeout=10)

            self.assertEqual(reply.at.seconds, request.at.seconds)
            self.assertEqual(reply.at.nanos, request.at.nanos)


if __name__ == "__main__":
    unittest.main()
