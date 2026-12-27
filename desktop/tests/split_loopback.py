# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

"""Проверки DNS, маршрутов и диагностики sing-box через локальные сокеты без TUN и WFP."""

import ipaddress
import json
import shutil
import socket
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

from gateway import headers
from split_gateway import PAGE_HOST, gateway
from split_resolver import ADDRESS, ADDRESS6, HOST, local_dns

HERE = Path(__file__).resolve().parent
ENGINE = Path(sys.argv[1]).resolve() if len(sys.argv) > 1 else HERE.parent / "engine" / "sing-box.exe"
TESTS = HERE / "bin/Release/net10.0/RelativeProxy.Tests.dll"


def hello(name):
    """Сформировать ClientHello с именем name без обращения к сети."""
    outgoing = ssl.MemoryBIO()
    tls = ssl.create_default_context().wrap_bio(ssl.MemoryBIO(), outgoing, server_hostname=name)
    try:
        tls.do_handshake()
    except ssl.SSLWantReadError:
        pass
    return outgoing.read()


def connect(port, target):
    """Открыть локальный CONNECT к target через порт port и вернуть сокет."""
    conn = socket.create_connection((HOST, port), timeout=5)
    conn.sendall(f"CONNECT {target} HTTP/1.1\r\nHost: {target}\r\n\r\n".encode("ascii"))
    assert b" 200 " in headers(conn)
    return conn


def resolve(port, name, qtype=1):
    """Передать ядру на порту port DNS-запрос имени name и типа qtype через TCP.

    Вернуть код ответа и адрес либо None при отсутствии записи."""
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
    """Проверить и вернуть виртуальный адрес для name и qtype через порт port."""
    rcode, address = resolve(port, name, qtype)
    network = "2001:2::/48" if qtype == 28 else "198.18.0.0/15"
    assert rcode == 0 and ipaddress.ip_address(address) in ipaddress.ip_network(network), (name, address)
    return address


def probe(port, name, target, calls):
    """Проверить выбор маршрута по имени name и адресу target через порт port.

    Вернуть полученные из calls маршрут и цель CONNECT, а также признак приёма данных."""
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
    """Создать серверный и клиентский контексты с одноразовым сертификатом для теста."""
    server = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
    with tempfile.TemporaryDirectory() as directory:
        cert, key = Path(directory) / "cert.pem", Path(directory) / "key.pem"
        openssl = shutil.which("openssl") or r"C:\Program Files\Git\usr\bin\openssl.exe"
        subprocess.run(
            [
                openssl, "req", "-x509", "-newkey", "rsa:2048", "-nodes", "-days", "1",
                "-subj", "/CN=" + PAGE_HOST, "-addext", "subjectAltName=DNS:" + PAGE_HOST,
                "-keyout", str(key), "-out", str(cert),
            ],
            check=True,
            stderr=subprocess.PIPE,
        )
        server.load_cert_chain(cert, key)
        client = ssl.create_default_context(cafile=str(cert))
    return server, client


def fetch_page(port, target, client, calls):
    """Получить страницу и значок по адресу target через локальный порт port.

    Контекст client проверяет сертификат, очередь calls подтверждает назначение CONNECT."""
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


def startup_failure(output, code):
    """Указать класс сбоя без вывода ключей, параметров конфигурации или строк лога."""
    tail = b"".join(output[-8:]).lower()
    categories = {
        b"bind:": "port conflict or denied bind",
        b"address already in use": "address in use",
        b"decode config": "configuration format",
        b"start inbound": "inbound startup",
        b"initialize inbound": "inbound configuration",
        b"initialize outbound": "outbound configuration",
        b"certificate": "test certificate",
    }
    reason = next((name for token, name in categories.items() if token in tail), "unknown startup error")
    return RuntimeError(f"sing-box startup failed ({code}, {reason})")


@contextmanager
def running_engine(config, port):
    """Запустить ядро с настройками config и дождаться открытия порта port.

    Вывод остаётся в памяти до проверки штатным обработчиком диагностики.
    """
    process = subprocess.Popen(
        [str(ENGINE), "run", "--disable-color", "-c", "stdin"],
        stdin=subprocess.PIPE,
        stdout=subprocess.PIPE,
        stderr=subprocess.STDOUT,
    )
    output = []
    reader = threading.Thread(target=output.extend, args=(process.stdout,), daemon=True)
    reader.start()
    try:
        process.stdin.write(json.dumps(config).encode())
        process.stdin.close()
        for _ in range(80):
            if process.poll() is not None:
                reader.join(timeout=2)
                raise startup_failure(output, process.returncode)
            try:
                socket.create_connection((HOST, port), timeout=0.1).close()
                break
            except OSError:
                time.sleep(0.1)
        else:
            raise TimeoutError("sing-box did not open the local test port")
        yield output
    finally:
        if process.poll() is None:
            process.terminate()
        process.wait(timeout=5)
        reader.join(timeout=5)
        assert not reader.is_alive()


def check_dns(port, client, calls, qtype, local):
    """Проверить DNS типа qtype через port, включая частный адрес local.

    Клиент client загружает страницу, очередь calls фиксирует разные имена с общим IP.
    """
    assert resolve(port, "missing.example", qtype) == (3, None)
    assert resolve(port, "lan.example", qtype) == (0, local)

    page_ip = fake_ip(port, PAGE_HOST, qtype)
    other_ip = fake_ip(port, "dual-stack.example", qtype)
    assert page_ip != other_ip
    fetch_page(port, page_ip, client, calls)
    assert probe(port, "dual-stack.example", other_ip, calls) == (
        "proxy", "dual-stack.example:443", True)
    for name in ("ipconfig.io", "mail.google.com", "accounts.google.com", "chatgpt.com"):
        assert probe(port, name, fake_ip(port, name, qtype), calls) == (
            "proxy", name + ":443", True)


def check_routes(scenario, port, client, calls, output):
    """Проверить правила scenario через порт port и TLS-клиент client.

    Сверить назначения из calls и дождаться ошибок ответа прокси в output.
    """
    if scenario == ["split"]:
        # При прямых правилах приложений сохраняем реальные адреса незаданных сайтов.
        assert resolve(port, PAGE_HOST) == (0, ADDRESS)
        assert resolve(port, PAGE_HOST, 28) == (0, ADDRESS6)
        return

    assert resolve(port, "v4.example", 28) == (0, None)
    for qtype, shared, local in ((1, ADDRESS, "10.0.0.9"), (28, ADDRESS6, "fd00::9")):
        check_dns(port, client, calls, qtype, local)
        if not scenario:
            continue

        direct_ip = fake_ip(port, "twitch.tv", qtype)
        assert probe(port, "twitch.tv", direct_ip, calls) == ("direct", "twitch.tv:443", True)
        authority = f"[{shared}]:443" if qtype == 28 else shared + ":443"
        assert probe(port, "twitch.tv", shared, calls) == ("direct", authority, True)
        if scenario == ["twitch-explicit"]:
            assert probe(port, "chatgpt.com", shared, calls) == ("proxy", "chatgpt.com:443", True)

        # Для общего IP без точного правила не подставляем имя и не повторяем запрос напрямую.
        assert probe(port, "unknown.example", shared, calls) == ("proxy", authority, False)
    if scenario:
        # Ядро может вывести ошибку уже после закрытия соединения.
        for _ in range(100):
            if sum(b"unexpected status: 502" in line for line in output) >= 2:
                break
            time.sleep(0.01)


def check_trace(scenario, output):
    """Передать вывод output парсеру Desktop и сверить события сценария scenario."""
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


def check(scenario, server, client, config=None):
    """Выполнить один сценарий с локальным DNS и двумя маршрутами.

    scenario задаёт правила, server и client обслуживают локальную страницу.
    Без явной конфигурации Android в config используется сборка Desktop.
    """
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
        with running_engine(config, port) as output:
            check_routes(scenario, port, client, calls, output)
        if scenario != ["split"]:
            check_trace(scenario, output)


def main():
    """Проверить конфигурации Windows и переданные через --android-configs примеры Android."""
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


if __name__ == "__main__":
    main()
