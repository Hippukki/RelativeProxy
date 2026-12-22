"""Exercise sing-box split routing on loopback. No TUN, WFP or external connections."""

import ipaddress
import json
import secrets
import shutil
import socket
import socketserver
import ssl
import struct
import subprocess
import sys
import tempfile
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
ADDRESS6 = "2001:db8::9"
PAGE_HOST = "site-" + secrets.token_hex(8) + ".example"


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
        if self.server.route == "proxy" and target in (ADDRESS + ":443", f"[{ADDRESS6}]:443"):
            self.request.sendall(b"HTTP/1.1 502 Bad Gateway\r\nContent-Length: 0\r\n\r\n")
            return
        self.request.sendall(b"HTTP/1.1 200 Connection established\r\n\r\n")
        self.request.settimeout(4)
        if target == PAGE_HOST + ":443":
            with self.server.tls.wrap_socket(self.request, server_side=True) as tls:
                request = read_headers(tls).split(b" ", 2)
                assert request[0] == b"GET" and request[1] in (b"/", b"/favicon.ico")
                body = request[1]
                tls.sendall(b"HTTP/1.1 200 OK\r\nConnection: close\r\nContent-Length: " +
                            str(len(body)).encode("ascii") + b"\r\n\r\n" + body)
            return
        if self.request.recv(4096):
            self.request.sendall(b"accepted")


@contextmanager
def gateway(route, calls, tls):
    with socketserver.ThreadingTCPServer((HOST, 0), Gateway) as server:
        server.route, server.calls, server.tls = route, calls, tls
        threading.Thread(target=server.serve_forever, daemon=True).start()
        try:
            yield dict(type="http", tag=route, server=HOST, server_port=server.server_address[1])
        finally:
            server.shutdown()


class Resolver(socketserver.BaseRequestHandler):
    """Reply with a real A/AAAA, an empty AAAA or NXDOMAIN. Never use public DNS."""

    def handle(self):
        packet, sock = self.request
        end = packet.index(b"\0", 12) + 5
        question = packet[12:end]
        qtype, = struct.unpack(">H", question[-4:-2])
        nxdomain = question.startswith(b"\x07missing")
        empty = question.startswith(b"\x02v4") and qtype == 28
        answer = b""
        if not (empty or nxdomain):
            if qtype == 28:
                address = "fd00::9" if question.startswith(b"\x03lan") else ADDRESS6
            else:
                address = "10.0.0.9" if question.startswith(b"\x03lan") else ADDRESS
            data = ipaddress.ip_address(address).packed
            answer = struct.pack(">HHHIH", 0xC00C, qtype, 1, 60, len(data)) + data
        flags = 0x8183 if nxdomain else 0x8180
        header = packet[:2] + struct.pack(">5H", flags, 1, int(bool(answer)), 0, 0)
        sock.sendto(header + question + answer, self.client_address)


@contextmanager
def local_dns():
    with socketserver.UDPServer((HOST, 0), Resolver) as server:
        threading.Thread(target=server.serve_forever, daemon=True).start()
        try:
            yield dict(type="udp", tag="remote", server=HOST, server_port=server.server_address[1])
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


def resolve(port, name, qtype=1):
    # The production DNS rule handles this DNS-over-TCP query inside sing-box.
    labels = b"".join(bytes([len(part)]) + part.encode("ascii") for part in name.split("."))
    question = struct.pack(">6H", 1, 0x0100, 1, 0, 0, 0) + labels + struct.pack(">BHH", 0, qtype, 1)
    with connect(port, ADDRESS + ":53") as conn:
        conn.sendall(struct.pack(">H", len(question)) + question)
        with conn.makefile("rb") as stream:
            size, = struct.unpack(">H", stream.read(2))
            answer = stream.read(size)
        assert len(answer) == size and answer[:2] == b"\0\1"
        rcode = answer[3] & 15
        if answer[6:8] == b"\0\0":
            return rcode, None
        assert answer[6:8] == b"\0\1"
        return rcode, str(ipaddress.ip_address(answer[-16:] if qtype == 28 else answer[-4:]))


def fake_ip(port, name, qtype=1):
    rcode, address = resolve(port, name, qtype)
    network = "2001:2::/48" if qtype == 28 else "198.18.0.0/15"
    assert rcode == 0 and ipaddress.ip_address(address) in ipaddress.ip_network(network), (name, address)
    return address


def probe(port, name, target, calls):
    authority = f"[{target}]:443" if ":" in target else target + ":443"
    with connect(port, authority) as conn:
        conn.sendall(hello(name))
        route, authority = calls.get(timeout=5)
        try:
            accepted = conn.recv(8) == b"accepted"
        except ConnectionResetError:
            accepted = False
        return route, authority, accepted


def tls_contexts():
    # The disposable server certificate is trusted only by the client in this process.
    server = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
    with tempfile.TemporaryDirectory() as directory:
        cert, key = Path(directory) / "cert.pem", Path(directory) / "key.pem"
        openssl = shutil.which("openssl") or r"C:\Program Files\Git\usr\bin\openssl.exe"
        subprocess.run([openssl, "req", "-x509", "-newkey", "rsa:2048", "-nodes", "-days", "1",
                        "-subj", "/CN=" + PAGE_HOST, "-addext", "subjectAltName=DNS:" + PAGE_HOST,
                        "-keyout", str(key), "-out", str(cert)], check=True, stderr=subprocess.PIPE)
        server.load_cert_chain(cert, key)
        client = ssl.create_default_context(cafile=str(cert))
    return server, client


def fetch_page(port, target, client, calls):
    authority = f"[{target}]:443" if ":" in target else target + ":443"
    for path in ("/", "/favicon.ico"):
        with connect(port, authority) as conn:
            with client.wrap_socket(conn, server_hostname=PAGE_HOST) as tls:
                tls.sendall(f"GET {path} HTTP/1.1\r\nHost: {PAGE_HOST}\r\n\r\n".encode("ascii"))
                with tls.makefile("rb") as stream:
                    response = stream.read()
                assert response.startswith(b"HTTP/1.1 200 OK\r\n")
                assert response.split(b"\r\n\r\n")[1] == path.encode("ascii")
        assert calls.get(timeout=5) == ("proxy", PAGE_HOST + ":443")


def check(scenario, server, client, config=None):
    if config is None:
        config = json.loads(subprocess.check_output(["dotnet", str(TESTS), "--emit", "http", *scenario]))
    with socket.socket() as test_socket:
        test_socket.bind((HOST, 0))
        port = test_socket.getsockname()[1]
    calls = Queue()
    with gateway("proxy", calls, server) as proxy, gateway("direct", calls, server) as direct, local_dns() as dns:
        proxy["tag"] = "upstream"
        config["inbounds"] = [dict(type="mixed", tag="tun-in", listen=HOST, listen_port=port)]
        config["route"]["auto_detect_interface"] = False
        config["outbounds"] = [proxy, direct] if scenario else [proxy]
        config["dns"]["servers"][0] = dns
        # Feed real engine output through the production parser. No raw lines reach CI or disk.
        process = subprocess.Popen([str(ENGINE), "run", "--disable-color", "-c", "stdin"],
                                   stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
        output = []
        reader = threading.Thread(target=output.extend, args=(process.stdout,), daemon=True)
        reader.start()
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
            if scenario == ["split"]:
                # Applications can go direct. DNS must remain unchanged for unlisted sites.
                assert resolve(port, PAGE_HOST) == (0, ADDRESS)
                assert resolve(port, PAGE_HOST, 28) == (0, ADDRESS6)
                return

            assert resolve(port, "v4.example", 28) == (0, None)
            for qtype, shared, local in ((1, ADDRESS, "10.0.0.9"), (28, ADDRESS6, "fd00::9")):
                assert resolve(port, "missing.example", qtype) == (3, None)
                assert resolve(port, "lan.example", qtype) == (0, local)
                # The gateway rejects numeric CONNECT. Two names resolve to the same IP.
                page_ip = fake_ip(port, PAGE_HOST, qtype)
                other_ip = fake_ip(port, "dual-stack.example", qtype)
                assert page_ip != other_ip
                fetch_page(port, page_ip, client, calls)
                assert probe(port, "dual-stack.example", other_ip, calls) == (
                    "proxy", "dual-stack.example:443", True)
                for name in ("ipconfig.io", "mail.google.com", "accounts.google.com", "chatgpt.com"):
                    assert probe(port, name, fake_ip(port, name, qtype), calls) == (
                        "proxy", name + ":443", True)
                if not scenario:
                    continue

                direct_ip = fake_ip(port, "twitch.tv", qtype)
                assert probe(port, "twitch.tv", direct_ip, calls) == ("direct", "twitch.tv:443", True)
                authority = f"[{shared}]:443" if qtype == 28 else shared + ":443"
                assert probe(port, "twitch.tv", shared, calls) == ("direct", authority, True)
                if scenario == ["twitch-explicit"]:
                    assert probe(port, "chatgpt.com", shared, calls) == ("proxy", "chatgpt.com:443", True)
                # No observed DNS or exact rule: do not guess a host from a shared address
                # or silently retry through the direct outbound after a 502.
                assert probe(port, "unknown.example", shared, calls) == ("proxy", authority, False)
            if scenario:
                # The connection closes before sing-box necessarily emits its error line.
                for _ in range(100):
                    if sum(b"unexpected status: 502" in line for line in output) >= 2:
                        break
                    time.sleep(0.01)
        finally:
            process.terminate()
            process.wait(timeout=5)
            reader.join(timeout=5)
            assert not reader.is_alive()

        records = subprocess.check_output(["dotnet", str(TESTS), "--read-network-trace"], input=b"".join(output))
        assert b"DEBUG" not in records
        assert PAGE_HOST.encode() not in records, "Do not retain successful sites"
        assert b"process path:" not in records and b"gateway_mac" not in records
        errors = [line for line in records.decode("ascii").splitlines() if "code=502" in line]
        if not scenario:
            assert not errors, "The full-tunnel fixture only sends connections by name"
            return
        assert len(errors) == 2, "Both gateway errors must be recorded even within five seconds"
        assert all("ERROR event=HttpStatus" in line and "route=proxy" in line and "phase=open" in line for line in errors)
        assert any("target=192.0.2.9:443" in line for line in errors)
        assert any("target=[2001:db8::9]:443" in line for line in errors)


if __name__ == "__main__":
    contexts = tls_contexts()
    for scenario in ([], ["split"], ["twitch"], ["twitch-explicit"]):
        check(scenario, *contexts)
    if "--android-configs" in sys.argv:
        directory = Path(sys.argv[sys.argv.index("--android-configs") + 1])
        for number, scenario in ((0, ["split"]), (1, []), (3, ["twitch"]), (4, ["twitch-explicit"])):
            config = json.loads((directory / f"config{number}.json").read_text(encoding="utf-8"))
            check(scenario, *contexts, config=config)
        print("Android routing fixtures passed")
    print("IPv4/IPv6 DNS, cached TLS, HTTPS page and favicon, direct exceptions and 502 controls passed")
