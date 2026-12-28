# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

"""Проверка реальных транспортов на локальных серверах sing-box с одноразовыми ключами."""

import base64
import json
import os
import shutil
import socket
import socketserver
import ssl
import subprocess
import sys
import tempfile
import time
from contextlib import ExitStack
from pathlib import Path

from gateway import readn, serve
from loopback import certificate
from split_loopback import ENGINE, TESTS, running_engine
from split_resolver import HOST


class Echo(socketserver.BaseRequestHandler):
    """Конечный сервер отражает только один тестовый пакет."""

    def handle(self):
        """Отразить маркер без обращения к внешней сети."""
        self.request.settimeout(8)
        try:
            self.request.sendall(readn(self.request, 12))
        except (OSError, EOFError):
            return


class LocalTLS(socketserver.BaseRequestHandler):
    """Локальный сервер TLS 1.3 для рукопожатия REALITY."""

    def handle(self):
        """Завершить проверку рукопожатия без обработки прикладного трафика."""
        self.request.settimeout(6)
        try:
            with self.server.tls.wrap_socket(self.request, server_side=True) as conn:
                conn.recv(1)
        except OSError:
            return


def pair():
    """Получить временные ключи для двух тестовых концов без вывода секретов."""
    values = subprocess.check_output([str(ENGINE), "generate", "reality-keypair"], text=True)
    return [row.split(":", 1)[1].strip() for row in values.splitlines() if ":" in row]


def android(serial, fixture):
    """Запустить обмен на выделенном эмуляторе. Передать только публичные параметры тестовых серверов."""
    if not serial.startswith("emulator-") or not serial[9:].isdigit():
        raise ValueError("Use a disposable emulator")
    adb = ["adb", "-s", serial]
    app = "app.relativeproxy.checks"
    payload = base64.urlsafe_b64encode(json.dumps(fixture).encode()).decode().rstrip("=")
    subprocess.run(adb + ["shell", "am", "force-stop", app], check=True, timeout=15)
    subprocess.run(adb + ["shell", "am", "start", "-W", "-n", app + "/app.relativeproxy.EngineTest",
                          "--es", "local", payload], check=True, timeout=30)
    pid = subprocess.check_output(adb + ["shell", "pidof", app], text=True, timeout=10).strip()
    assert pid.isdigit()
    for _ in range(50):
        output = subprocess.check_output(adb + ["logcat", "-d", "--pid", pid, "-s", "RPCheck:I"],
                                         text=True, encoding="utf-8", timeout=10)
        if "PASS" in output or "FAIL" in output:
            print(output)
            assert "PASS" in output and output.count("Protocol out-") == 3
            return
        time.sleep(1)
    raise TimeoutError("Android test")


def reserve(stack, protocol):
    """Удерживать сокет нужного транспорта до выделения всех портов тестовой конфигурации."""
    listener = stack.enter_context(socket.socket(socket.AF_INET, protocol))
    if os.name == "nt":
        listener.setsockopt(socket.SOL_SOCKET, socket.SO_EXCLUSIVEADDRUSE, 1)
    listener.bind((HOST, 0))
    return listener.getsockname()[1]


def configure(servers, handshake, echo, cert, key, reservations):
    """Заменить внешние адреса локальными и доверять только временному сертификату стенда."""
    incoming = []
    outgoing = []
    rules = []
    tests = []
    fixture = dict(echo=echo, certificate=cert.read_text())
    for server in servers:
        tag = server["tag"]
        if tag not in ("out-a", "out-b", "out-c"):
            continue
        protocol = socket.SOCK_DGRAM if server["type"] == "hysteria2" else socket.SOCK_STREAM
        endpoint = reserve(reservations, protocol)
        client = reserve(reservations, socket.SOCK_STREAM)
        target = dict(type=server["type"], tag="test-" + tag, listen=HOST, listen_port=endpoint)
        fixture[tag] = dict(port=endpoint)
        server.update(server=HOST, server_port=endpoint)
        server.pop("domain_resolver", None)
        server["tls"]["server_name"] = "proxy.test"
        if target["type"] == "vless":
            private, public = pair()
            fixture[tag]["public"] = public
            reality = server["tls"]["reality"]
            reality["public_key"] = public
            target["users"] = [dict(uuid=server["uuid"], flow=server.get("flow", ""))]
            target["tls"] = dict(enabled=True, server_name="proxy.test",
                                 reality=dict(enabled=True, private_key=private, short_id=[reality["short_id"]],
                                              handshake=dict(server=HOST, server_port=handshake)))
            if "transport" in server:
                target["transport"] = server["transport"]
        else:
            server["tls"]["certificate"] = cert.read_text()
            target["tls"] = dict(enabled=True, certificate=cert.read_text(), key=key.read_text())
            target["users"] = [dict(name="demo", password=server["password"])]
        incoming.append(target)
        incoming.append(dict(type="direct", tag="send-" + tag, listen=HOST, listen_port=client,
                             network="tcp", override_address=HOST, override_port=echo))
        rules.append(dict(inbound="send-" + tag, action="route", outbound=tag))
        rules.append(dict(inbound="test-" + tag, ip_cidr=HOST + "/32", port=echo,
                          action="route", outbound="local"))
        outgoing.append(server)
        tests.append((tag, client))

    assert len(tests) == 3
    outgoing.extend([dict(type="direct", tag="local"), dict(type="block", tag="stop")])
    config = dict(inbounds=incoming, outbounds=outgoing, route=dict(rules=rules, final="stop"))
    return config, tests, fixture


def run(servers, handshake, echo, cert, key):
    """Освободить сразу все порты для ядра и проверить передачу через каждый из трёх выходов."""
    with ExitStack() as reservations:
        config, tests, fixture = configure(servers, handshake, echo, cert, key, reservations)
    with running_engine(config, tests[0][1]):
        for tag, client in tests:
            marker = os.urandom(12)
            with socket.create_connection((HOST, client), timeout=12) as sock:
                sock.sendall(marker)
                assert readn(sock, len(marker)) == marker
            print("Local exchange passed:", tag)
        if "--android-serial" in sys.argv:
            android(sys.argv[sys.argv.index("--android-serial") + 1], fixture)


def main():
    """Исключить внешние серверы и системное хранилище сертификатов из теста."""
    if not shutil.which("openssl") and os.name == "nt":
        os.environ["PATH"] += os.pathsep + r"C:\Program Files\Git\usr\bin"
    with tempfile.TemporaryDirectory() as folder:
        cert, key = certificate(Path(folder))
        tls = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
        tls.minimum_version = ssl.TLSVersion.TLSv1_3
        tls.set_alpn_protocols(["h2", "http/1.1"])
        tls.load_cert_chain(cert, key)
        settings = json.loads(subprocess.check_output(["dotnet", str(TESTS), "--managed-config"]))
        with serve(LocalTLS, tls=tls) as hello, serve(Echo) as echo:
            run(settings["outbounds"], hello.server_address[1], echo.server_address[1], cert, key)


if __name__ == "__main__":
    main()
