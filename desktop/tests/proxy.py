# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

"""Локальная имитация HTTP- и HTTPS-прокси с тестовой авторизацией."""

import base64
import socketserver
import ssl

from gateway import headers, readn
from nested_tls import NestedTLS

AUTH = b"Basic " + base64.b64encode(b"demo:t:est@ #123")


class Proxy(socketserver.BaseRequestHandler):
    """Обработчик CONNECT с ответами для тестового сайта и DNS."""

    def handle(self):
        """Принять соединение в выбранном режиме и сохранить неожиданные ошибки."""
        conn = self.request
        conn.settimeout(8)
        try:
            if self.server.secure:
                conn = self.server.tls.wrap_socket(conn, server_side=True)
            self.handle_connect(conn)
        except (ssl.SSLError, ConnectionError, EOFError, TimeoutError):
            # Клиент закрывает соединение при проверке доступности или отказе TLS.
            pass
        except Exception as error:
            self.server.errors.append(repr(error))
        finally:
            conn.close()

    def handle_connect(self, conn):
        """Проверить авторизацию в conn и выбрать ответ по адресу назначения."""
        request = headers(conn)
        destination = request.split(b" ")[1]
        authorized = b"proxy-authorization: " + AUTH.lower() + b"\r\n" in request.lower()
        self.server.calls.append((destination, authorized))
        if not authorized or self.server.deny:
            conn.sendall(
                b"HTTP/1.1 407 Proxy Authentication Required\r\n"
                b'Proxy-Authenticate: Basic realm="test"\r\n'
                b"Content-Length: 0\r\n\r\n"
            )
            return

        conn.sendall(b"HTTP/1.1 200 Connection established\r\n\r\n")
        if destination == b"1.1.1.1:443":
            self.answer_dns(conn)
        elif destination == b"example.test:443" and readn(conn, 4) == b"ping":
            conn.sendall(b"pong")

    def answer_dns(self, conn):
        """Вернуть тестовый адрес 192.0.2.9 через вложенный TLS в conn."""
        inner = NestedTLS(conn, self.server.doh)
        head = headers(inner)
        assert head.startswith(b"POST /dns-query ")
        size = int(head.lower().split(b"content-length: ")[1].split(b"\r")[0])
        query = readn(inner, size)
        end = query.index(b"\0", 12) + 5
        response = (
            query[:2]
            + b"\x81\x80\0\1\0\1\0\0\0\0"
            + query[12:end]
            + bytes.fromhex("c00c000100010000003c0004c0000209")
        )
        inner.sendall(
            b"HTTP/1.1 200 OK\r\nContent-Type: application/dns-message\r\n"
            b"Connection: close\r\nContent-Length: "
            + str(len(response)).encode()
            + b"\r\n\r\n"
            + response
        )
        inner.close()
