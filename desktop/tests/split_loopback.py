"""Exercise sing-box split routing on loopback. No TUN, WFP or external connections."""

import ipaddress
import json
import socket
import socketserver
import ssl
import struct
import subprocess
import sys
import threading
import time
from contextlib import contextmanager
from pathlib import Path
from queue import Queue

HERE = Path(__file__).resolve().parent
ENGINE = Path(sys.argv[1]).resolve() if len(sys.argv) > 1 else HERE.parent / "engine" / "sing-box.exe"
TESTS = HERE / "bin/Release/net10.0/Tests.dll"
HOST = "127.0.0.1"
ADDRESS = "192.0.2.9"


def read_headers(conn):
    data = b""
    while b"\r\n\r\n" not in data:
        chunk = conn.recv(4096)
        if not chunk or len(data) > 8192:
            raise RuntimeError("Incomplete HTTP headers")
        data += chunk
    return data


class Gateway(socketserver.BaseRequestHandler):
    def handle(self):
        target = read_headers(self.request).split(b" ", 2)[1].decode("ascii")
        self.server.calls.put((self.server.route, target))
        if self.server.route == "proxy" and target == ADDRESS + ":443":
            self.request.sendall(b"HTTP/1.1 502 Bad Gateway\r\nContent-Length: 0\r\n\r\n")
            return
        self.request.sendall(b"HTTP/1.1 200 Connection established\r\n\r\n")
        self.request.settimeout(4)
        if self.request.recv(4096):
            self.request.sendall(b"accepted")


@contextmanager
def gateway(route, calls):
    with socketserver.ThreadingTCPServer((HOST, 0), Gateway) as server:
        server.route, server.calls = route, calls
        threading.Thread(target=server.serve_forever, daemon=True).start()
        try:
            yield dict(type="http", tag=route, server=HOST, server_port=server.server_address[1])
        finally:
            server.shutdown()


def hello(name):
    outgoing = ssl.MemoryBIO()
    tls = ssl.create_default_context().wrap_bio(ssl.MemoryBIO(), outgoing, server_hostname=name)
    try:
        tls.do_handshake()
    except ssl.SSLWantReadError:
        pass
    return outgoing.read()


def connect(port, target):
    conn = socket.create_connection((HOST, port), timeout=5)
    conn.sendall(f"CONNECT {target} HTTP/1.1\r\nHost: {target}\r\n\r\n".encode("ascii"))
    assert b" 200 " in read_headers(conn)
    return conn


def fake_ip(port, name):
    # The production DNS rule handles this DNS-over-TCP query inside sing-box.
    labels = b"".join(bytes([len(part)]) + part.encode("ascii") for part in name.split("."))
    question = struct.pack(">6H", 1, 0x0100, 1, 0, 0, 0) + labels + b"\0\0\1\0\1"
    with connect(port, ADDRESS + ":53") as conn:
        conn.sendall(struct.pack(">H", len(question)) + question)
        with conn.makefile("rb") as stream:
            size, = struct.unpack(">H", stream.read(2))
            answer = stream.read(size)
        assert len(answer) == size and answer[:2] == b"\0\1" and answer[6:8] == b"\0\1"
        ip = ipaddress.ip_address(answer[-4:])
        assert ip in ipaddress.ip_network("198.18.0.0/15")
        return str(ip)


def probe(port, name, target, calls):
    with connect(port, target + ":443") as conn:
        conn.sendall(hello(name))
        route, authority = calls.get(timeout=5)
        try:
            accepted = conn.recv(8) == b"accepted"
        except ConnectionResetError:
            accepted = False
        return route, authority, accepted


def check():
    config = json.loads(subprocess.check_output(["dotnet", str(TESTS), "--emit", "http", "twitch"]))
    with socket.socket() as test_socket:
        test_socket.bind((HOST, 0))
        port = test_socket.getsockname()[1]
    calls = Queue()
    with gateway("proxy", calls) as proxy, gateway("direct", calls) as direct:
        proxy["tag"] = "upstream"
        config["inbounds"] = [dict(type="mixed", listen=HOST, listen_port=port)]
        config["route"]["auto_detect_interface"] = False
        config["log"] = {"disabled": True}  # The negative control intentionally returns 502.
        config["outbounds"] = [proxy, direct]
        process = subprocess.Popen([str(ENGINE), "run", "--disable-color", "-c", "stdin"], stdin=subprocess.PIPE)
        try:
            process.stdin.write(json.dumps(config).encode())
            process.stdin.close()
            for _ in range(80):
                if process.poll() is not None:
                    raise RuntimeError("sing-box startup failed")
                try:
                    socket.create_connection((HOST, port), timeout=0.1).close()
                    break
                except OSError:
                    time.sleep(0.1)
            for name in ("mail.google.com", "accounts.google.com", "chatgpt.com", "twitch.tv"):
                address = fake_ip(port, name)
                direct_route = name == "twitch.tv"
                expected_route = "direct" if direct_route else "proxy"
                for target in (address, ADDRESS):
                    authority = ADDRESS if direct_route and target == ADDRESS else name
                    result = probe(port, name, target, calls)
                    assert result == (expected_route, authority + ":443", True), (name, target, result)
            # Same cached IP, unrelated TLS name. Check the synthetic 502 is actually enforced.
            assert probe(port, "example.org", ADDRESS, calls) == ("proxy", ADDRESS + ":443", False)
            print("Split DNS, cached TLS, direct exception and negative control passed")
        finally:
            process.terminate()
            process.wait(timeout=5)


if __name__ == "__main__":
    check()
