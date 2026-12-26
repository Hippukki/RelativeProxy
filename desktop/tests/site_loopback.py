# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

"""Проверки повторного открытия сайтов, обложек, перемотки, чата и отправки сообщения через настоящее ядро.

Имена нужны только для выбора правил и проверки TLS. Вместо доступа к сайтам используются локальные
приёмники с временным сертификатом. В системное хранилище сертификатов ничего не добавляется.
"""

import base64
import hashlib
import json
import os
import shutil
import socketserver
import ssl
import subprocess
import sys
import tempfile
from contextlib import ExitStack, contextmanager
from pathlib import Path

from gateway import headers, readn
from managed_loopback import control, local_exits
from split_loopback import TESTS, connect, fake_ip

HOSTS = (
    "new.delivery.test", "old.delivery.test", "only.edge.test", "child.only.edge.test",
    "files.twitch.tv", "x.files.twitch.tv", "channel.youtube",
    "www.youtube.com", "i.ytimg.com", "r1.googlevideo.com", "www.twitch.tv",
    "video-weaver.test.ttvnw.net", "irc-ws.chat.twitch.tv", "chatgpt.com", "api.openai.com",
)
SEGMENT = bytes(range(256)) * 512
CHAT_GUID = "258EAFA5-E914-47DA-95CA-C5AB0DC85B11"


def contexts():
    """Подготовить TLS только в памяти проверяющего клиента и локальных выходов."""
    server = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
    client = ssl.SSLContext(ssl.PROTOCOL_TLS_CLIENT)
    with tempfile.TemporaryDirectory() as folder:
        cert, key = Path(folder) / "sites.pem", Path(folder) / "sites.key"
        names = ",".join("DNS:" + name for name in HOSTS)
        openssl = shutil.which("openssl") or r"C:\Program Files\Git\usr\bin\openssl.exe"
        subprocess.run(
            [openssl, "req", "-x509", "-newkey", "rsa:2048", "-nodes", "-days", "1",
             "-subj", "/CN=local-routing.test", "-addext", "subjectAltName=" + names,
             "-keyout", str(key), "-out", str(cert)],
            check=True, stdout=subprocess.DEVNULL, stderr=subprocess.PIPE,
        )
        server.load_cert_chain(cert, key)
        client.load_verify_locations(cafile=str(cert))
    return server, client


def fields(request):
    """Получить пары заголовков для проверки ответов стенда."""
    return dict(line.split(b": ", 1) for line in request.split(b"\r\n")[1:] if line)


def accept_key(key):
    """Сформировать стандартный ответ WebSocket на одноразовый ключ рукопожатия."""
    return base64.b64encode(hashlib.sha1(key + CHAT_GUID.encode("ascii")).digest())


class LocalSite(socketserver.BaseRequestHandler):
    """Ответить внутри TLS, приложив метку реально использованного выхода."""

    def handle(self):
        """Принять CONNECT от ядра и обработать один тестовый обмен."""
        self.request.settimeout(8)
        try:
            target = headers(self.request).split(b" ", 2)[1]
            self.server.calls.append(target)
            self.request.sendall(b"HTTP/1.1 200 OK\r\n\r\n")
            with self.server.tls.wrap_socket(self.request, server_side=True) as tls:
                request = headers(tls)
                params = fields(request)
                if params.get(b"Upgrade") == b"websocket":
                    self.chat(tls, params)
                else:
                    self.page(tls, request, params)
        except (OSError, EOFError):
            return

    def page(self, tls, request, params):
        """Отразить сообщение или отдать запрошенный фрагмент тестового видеопотока."""
        status = b"200 OK"
        body = request.split(b" ", 2)[1]
        if request.startswith(b"POST "):
            body = readn(tls, int(params[b"Content-Length"]))
        if b"Range" in params:
            start = int(params[b"Range"].split(b"=")[1].split(b"-")[0])
            body = SEGMENT[start:]
            status = b"206 Partial Content"
        tls.sendall(b"HTTP/1.1 " + status + b"\r\nVia: " + self.server.tag +
                    b"\r\nContent-Length: " + str(len(body)).encode() + b"\r\n\r\n" + body)

    def chat(self, tls, params):
        """Подтвердить переход на WebSocket и вернуть первое сообщение вместе с меткой."""
        response = accept_key(params[b"Sec-WebSocket-Key"])
        tls.sendall(b"HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n"
                    b"Sec-WebSocket-Accept: " + response + b"\r\n\r\n")
        opcode, size = readn(tls, 2)
        assert opcode == 0x81 and size & 0x80
        mask = readn(tls, 4)
        masked = readn(tls, size & 0x7f)
        message = bytes(value ^ mask[index % 4] for index, value in enumerate(masked))
        body = self.server.tag + b"/" + message
        tls.sendall(bytes([0x81, len(body)]) + body)


@contextmanager
def site(port, client, host):
    """Открыть новое соединение по FakeIP и проверить имя сервера в TLS."""
    address = fake_ip(port, host)
    with connect(port, address + ":443") as stream:
        with client.wrap_socket(stream, server_hostname=host) as tls:
            yield tls


def request(port, client, host, target, via, offset=None, payload=None):
    """Проверить фактический выход и содержимое ответа на GET, GET Range или POST."""
    with site(port, client, host) as tls:
        method = "POST" if payload is not None else "GET"
        header = f"{method} {target} HTTP/1.1\r\nHost: {host}\r\nConnection: close\r\n"
        if offset is not None:
            header += f"Range: bytes={offset}-\r\n"
        if payload is not None:
            header += f"Content-Length: {len(payload)}\r\n"
        tls.sendall((header + "\r\n").encode() + (payload or b""))
        answer = headers(tls)
        assert answer.startswith(b"HTTP/1.1 206 " if offset is not None else b"HTTP/1.1 200 ")
        params = fields(answer)
        assert params[b"Via"] == via, (host, params[b"Via"])
        expected = SEGMENT[offset:] if offset is not None else payload or target.encode()
        assert readn(tls, int(params[b"Content-Length"])) == expected


def chat(port, client):
    """Отправить замаскированный кадр чата через прямое направление."""
    host = "irc-ws.chat.twitch.tv"
    with site(port, client, host) as tls:
        key = base64.b64encode(os.urandom(16))
        tls.sendall(b"GET /chat HTTP/1.1\r\nHost: " + host.encode() +
                    b"\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Version: 13\r\n"
                    b"Sec-WebSocket-Key: " + key + b"\r\n\r\n")
        answer = headers(tls)
        assert answer.startswith(b"HTTP/1.1 101 ")
        assert fields(answer)[b"Sec-WebSocket-Accept"] == accept_key(key)
        message = b"demo-chat"
        mask = os.urandom(4)
        body = bytes(value ^ mask[index % 4] for index, value in enumerate(message))
        tls.sendall(bytes([0x81, 0x80 | len(body)]) + mask + body)
        opcode, length = readn(tls, 2)
        assert opcode == 0x81 and readn(tls, length) == b"direct/" + message


def verify(config, api):
    """Разрешить клиентские селекторы через локальный API и сверить список оплаченных обращений."""
    server, client = contexts()
    with ExitStack() as stack:
        port, calls = stack.enter_context(local_exits(config, api, handler=LocalSite, tls=server))
        select, _ = stack.enter_context(control(api["listen_port"], api["secret"]))
        select("cap-a out-a")
        select("cap-paid out-paid")
        select("via-video cap-a")
        select("via-work cap-paid")
        select("via-live direct")
        select("via-live cap-paid", "denied")
        select("via-video cap-paid", "denied")
        for host in ("only.edge.test", "new.delivery.test", "files.twitch.tv", "channel.youtube"):
            request(port, client, host, "/v2fly", b"out-a")
        for host in ("old.delivery.test", "child.only.edge.test", "x.files.twitch.tv"):
            request(port, client, host, "/other", b"direct")
        request(port, client, "www.youtube.com", "/watch", b"out-a")
        request(port, client, "i.ytimg.com", "/image", b"out-a")
        for offset in (0, 100000, 4192):
            request(port, client, "r1.googlevideo.com", "/stream", b"out-a", offset)
        for _ in range(2):
            request(port, client, "www.twitch.tv", "/live", b"direct")
            request(port, client, "video-weaver.test.ttvnw.net", "/chunk", b"direct", 0)
            chat(port, client)
            request(port, client, "chatgpt.com", "/dialog", b"out-paid")
            request(port, client, "api.openai.com", "/message", b"out-paid", payload=b"demo-message")
        assert calls["out-paid"] == [b"chatgpt.com:443", b"api.openai.com:443"] * 2
        assert len(calls["direct"]) == 9 and len(calls["out-a"]) == 9


def main():
    """Проверить конфигурацию Windows и, если указан каталог, фактические правила Android."""
    desktop = json.loads(subprocess.check_output(["dotnet", str(TESTS), "--site-config"]))
    api = desktop["services"][0]
    verify(desktop, api)
    print("Windows: HTTPS pages, thumbnails, seek, direct stream, WSS chat and paid POST passed")
    if "--android-configs" in sys.argv:
        folder = Path(sys.argv[sys.argv.index("--android-configs") + 1])
        verify(json.loads((folder / "config-sites.json").read_text(encoding="utf-8")), api)
        print("Android rules: HTTPS pages, thumbnails, seek, direct stream, WSS chat and paid POST passed")


if __name__ == "__main__":
    main()
