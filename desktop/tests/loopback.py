# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

"""Проверки клиента и sing-box на локальных сокетах без изменения маршрутов Windows.

Сначала собрать RelativeProxy.Tests.csproj. Ключ --client-only запускает только пробы .NET.
Ключ --probes дополнительно проверяет конфигурации без запуска туннеля.
"""

import argparse
import json
import os
import socket
import ssl
import struct
import subprocess
import tempfile
import time
from pathlib import Path

from gateway import headers, readn, serve
from proxy import AUTH, Proxy
from trace_server import TraceServer

HERE = Path(__file__).resolve().parent
DOTNET = ["dotnet", str(HERE / "bin/Release/net10.0/RelativeProxy.Tests.dll")]
DEFAULT_ENGINE = HERE.parent / "engine/sing-box.exe"
count = 0


def check(value, why):
    """Учесть успешную проверку value или завершить тест с пояснением why."""
    global count
    if not value:
        raise AssertionError(why)
    count += 1


def certificate(directory):
    """Создать в directory одноразовую пару сертификата и ключа для локальных серверов."""
    cert = directory / "server.pem"
    key = directory / "server.key"
    names = "DNS:proxy.test,DNS:one.one.one.one,DNS:cloudflare-dns.com,IP:1.1.1.1"
    subprocess.run(
        [
            "openssl", "req", "-x509", "-newkey", "rsa:2048", "-nodes", "-days", "1",
            "-subj", "/CN=proxy.test", "-addext", "subjectAltName=" + names,
            "-keyout", str(key), "-out", str(cert),
        ],
        stdout=subprocess.DEVNULL,
        stderr=subprocess.DEVNULL,
        check=True,
    )
    return cert, key


def ssl_server(cert, key):
    """Создать контекст HTTP/1.1 поверх TLS с сертификатом cert и ключом key."""
    context = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
    context.load_cert_chain(str(cert), str(key))
    context.set_alpn_protocols(["http/1.1"])
    return context


def port():
    """Получить номер свободного локального порта для временного входа ядра."""
    with socket.socket() as sock:
        sock.bind(("127.0.0.1", 0))
        return sock.getsockname()[1]


def probe(scheme, host, proxy, env):
    """Запустить проверку .NET и вернуть код завершения и вывод процесса.

    scheme и host задают протокол и имя сервера, proxy предоставляет локальный порт.
    env содержит настройки доверия только для дочернего процесса.
    """
    args = DOTNET + ["--probe", scheme, host, str(proxy.server_address[1])]
    return subprocess.run(args, env=env, timeout=18, stdout=subprocess.PIPE)


def tunnel(inport, host):
    """Открыть CONNECT к host через локальный порт inport и вернуть сокет."""
    sock = socket.create_connection(("127.0.0.1", inport), 5)
    try:
        sock.settimeout(8)
        sock.sendall(b"CONNECT " + host + b" HTTP/1.1\r\nHost: " + host + b"\r\n\r\n")
        check(b" 200 " in headers(sock), "inbound CONNECT")
        return sock
    except Exception:
        sock.close()
        raise


def check_configs(scheme, engine):
    """Проверить конфигурации протокола scheme ядром engine и вернуть полный план."""
    def emit(*scenario):
        """Получить и проверить JSON для выбранного сценария маршрутизации."""
        raw = subprocess.check_output(DOTNET + ["--emit", scheme, *scenario])
        subprocess.run([engine, "check", "-c", "stdin"], input=raw, timeout=15, check=True)
        return json.loads(raw)

    config = emit()
    check(config["inbounds"][0]["type"] == "tun", "production format")
    for scenario in ("split", "sites", "apps", "twitch", "twitch-explicit", "twitch-direct"):
        plan = emit(scenario)
        check(plan["outbounds"][1]["type"] == "direct", scenario + " production format")
    return config


def check_proxy(scheme, proxy, env):
    """Проверить CONNECT, отказ авторизации и проверку имени сервера.

    scheme задаёт протокол, proxy принимает запросы, env используется для проб .NET.
    """
    check(probe(scheme, "proxy.test", proxy, env).returncode == 0, "C# CONNECT")
    check(proxy.calls[-1] == (b"1.1.1.1:443", True), "C# target/auth")
    if proxy.secure:
        before = len(proxy.calls)
        bad_tls = probe(scheme, "wrong.test", proxy, env)
        check(bad_tls.returncode != 0, "reject wrong certificate")
        check(b"ProxyTlsFailed" in bad_tls.stdout and b"wrong.test" not in bad_tls.stdout, "TLS diagnosis")
        check(len(proxy.calls) == before, "no password to untrusted TLS server")

    proxy.deny = True
    denied = probe(scheme, "proxy.test", proxy, env)
    check(denied.returncode != 0 and b"407" in denied.stdout, "reject 407")
    check(
        b"ProxyRejected code=407" in denied.stdout
        and all(value not in denied.stdout for value in (b"demo", b"proxy.test", AUTH)),
        "sanitized denial",
    )
    proxy.deny = False
    proxy.calls.clear()


def wait_for_engine(process, inport):
    """Дождаться приёма соединений процессом process на порту inport."""
    for _ in range(70):
        if process.poll() is not None:
            raise RuntimeError("Ядро завершилось до открытия порта")
        try:
            socket.create_connection(("127.0.0.1", inport), 0.2).close()
            return
        except OSError:
            time.sleep(0.1)
    raise TimeoutError("Ядро не открыло локальный порт")


def check_data_path(inport, proxy):
    """Проверить передачу данных и DNS через inport и отказ локального proxy."""
    with tunnel(inport, b"example.test:443") as sock:
        sock.sendall(b"ping")
        check(readn(sock, 4) == b"pong", "data path")
    check(proxy.calls[-1] == (b"example.test:443", True), "engine CONNECT auth")

    with tunnel(inport, b"192.0.2.9:53") as sock:
        query = bytes.fromhex("1a2b01000001000000000000") + b"\x07example\x04test\x00\x00\x01\x00\x01"
        sock.sendall(struct.pack(">H", len(query)) + query)
        size = struct.unpack(">H", readn(sock, 2))[0]
        reply = readn(sock, size)
        check(
            reply[:2] == b"\x1a\x2b" and b"\xc0\x00\x02\x09" in reply,
            "DNS through authenticated DoH detour",
        )
    check((b"1.1.1.1:443", True) in proxy.calls, "DNS is proxied")
    check(not proxy.errors, "local server errors " + str(proxy.errors))

    proxy.deny = True
    try:
        with tunnel(inport, b"example.test:443") as sock:
            sock.sendall(b"ping")
            response = sock.recv(4)
    except (ConnectionError, EOFError, TimeoutError):
        response = b""
    check(not response, "no data on 407")


def check_engine(engine, config, proxy, env):
    """Запустить engine с настройками config и проверить путь через локальный proxy.

    Только дочерний процесс получает переменные env. Вход TUN заменён локальным сокетом.
    """
    inport = port()
    config["inbounds"] = [dict(type="mixed", listen="127.0.0.1", listen_port=inport)]
    config["outbounds"][0].update(server="127.0.0.1", server_port=proxy.server_address[1])
    config["route"]["auto_detect_interface"] = False
    command = [engine, "run", "--disable-color", "-c", "stdin"]
    process = subprocess.Popen(command, stdin=subprocess.PIPE, env=env)
    try:
        with process.stdin:
            process.stdin.write(json.dumps(config).encode())
        wait_for_engine(process, inport)
        check_data_path(inport, proxy)
    finally:
        process.terminate()
        process.wait(timeout=10)


def run(scheme, options, tls, doh, env):
    """Выполнить выбранные проверки для одного протокола scheme.

    options задаёт режим и путь к ядру, tls и doh обслуживают внешний и внутренний
    каналы, env задаёт окружение проверяемого клиента.
    """
    config = None if options.client_only else check_configs(scheme, options.engine)
    with serve(
        Proxy, tls=tls, doh=doh, calls=[], errors=[], secure=scheme == "https", deny=False
    ) as proxy:
        check_proxy(scheme, proxy, env)
        if options.client_only:
            print(scheme.upper(), "C# probe passed")
            return
        if options.probes:
            print(scheme.upper(), "C# probe and production sing-box check passed")
            return
        check_engine(options.engine, config, proxy, env)
    print(scheme.upper(), "passed")


def trace_checks(tls, env):
    """Проверить определение IP на сервере tls с окружением клиента env."""
    with serve(TraceServer, tls=tls, seen=[]) as server:
        def fetch(mode, host="one.one.one.one"):
            """Запросить ответ вида mode с именем сервера host и вернуть результат .NET."""
            server.mode = mode
            args = DOTNET + ["--local-trace", str(server.server_address[1]), host]
            cancel = mode in ("wait", "partial")
            if cancel:
                args.append("cancel")
            return subprocess.run(args, env=env, timeout=4 if cancel else 12, stdout=subprocess.PIPE)

        for mode in ("plain", "chunked"):
            result = fetch(mode)
            check(
                result.returncode == 0 and result.stdout == b"203.0.113.42,NL",
                "trace response: " + str(result.stdout),
            )
            local, head = server.seen[-1]
            check(local == "127.0.0.2", "bind to the requested interface")
            check(
                head.startswith(b"get /cdn-cgi/trace http/1.1\r\n") and b"host: one.one.one.one" in head,
                "HTTPS trace host",
            )
            check(b"authorization:" not in head and b"cookie:" not in head, "no credentials")

        before = len(server.seen)
        check(
            fetch("plain", "wrong.test").returncode != 0 and len(server.seen) == before,
            "trace TLS certificate validation",
        )
        check(fetch("redirect").returncode != 0 and len(server.seen) == before + 1, "do not follow redirects")
        check(fetch("large").returncode != 0, "bounded response")
        check(fetch("wait").returncode != 0, "cancel pending response")
        check(fetch("partial").returncode != 0, "cancel mid-body")
    print("HTTPS exit lookup passed")


def main():
    """Подготовить временный сертификат и выполнить проверки обоих протоколов."""
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("engine", type=Path, nargs="?", default=DEFAULT_ENGINE)
    parser.add_argument("--client-only", action="store_true", help="Проверить только клиент .NET")
    parser.add_argument("--probes", action="store_true", help="Проверить конфигурации без запуска ядра")
    options = parser.parse_args()
    options.engine = str(options.engine.resolve())

    with tempfile.TemporaryDirectory() as tmp:
        cert, key = certificate(Path(tmp))
        env = dict(os.environ, SSL_CERT_FILE=str(cert))
        tls = ssl_server(cert, key)
        doh = ssl_server(cert, key)
        trace_checks(tls, env)
        for scheme in ("http", "https"):
            run(scheme, options, tls, doh, env)
    print(count, "loopback assertions passed")


if __name__ == "__main__":
    main()
