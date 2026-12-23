# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

"""Локальная проверка чтения сведений о выходе через HTTPS."""

import socketserver
import ssl

from gateway import headers


class TraceServer(socketserver.BaseRequestHandler):
    """Обработчик контрольного HTTPS-запроса с управляемым видом ответа."""

    def handle(self):
        """Запомнить адрес и заголовки, затем воспроизвести выбранный сценарий."""
        try:
            self.request.settimeout(4)
            with self.server.tls.wrap_socket(self.request, server_side=True) as conn:
                head = headers(conn)
                self.server.seen.append((self.client_address[0], head.lower()))
                self.respond(conn, self.server.mode)
        except (ssl.SSLError, ConnectionError, EOFError, TimeoutError):
            # В сценариях отмены и неверного имени клиент прерывает обмен.
            pass

    @staticmethod
    def respond(conn, mode):
        """Отправить в conn ответ вида mode или дождаться отмены клиентом."""
        if mode in ("wait", "partial"):
            if mode == "partial":
                conn.sendall(
                    b"HTTP/1.1 200 OK\r\nContent-Length: 250\r\n\r\nip=203.0.113.42\nloc=NL\n"
                )
            conn.recv(1)
            return
        if mode == "redirect":
            conn.sendall(b"HTTP/1.1 302 Found\r\nLocation: /other\r\nContent-Length: 0\r\n\r\n")
            return

        body = b"fl=01\nh=one.one.one.one\nip=203.0.113.42\ncolo=LHR\nloc=NL\ntls=TLSv1.3\n"
        if mode == "large":
            body += b"x" * 4097
        if mode == "chunked":
            conn.sendall(b"HTTP/1.1 200 OK\r\nTransfer-Encoding: chunked\r\n\r\n")
            for part in (body[:8], body[8:]):
                conn.sendall(f"{len(part):x}\r\n".encode() + part + b"\r\n")
            conn.sendall(b"0\r\n\r\n")
            return
        head = f"HTTP/1.1 200 OK\r\nContent-Length: {len(body)}\r\n\r\n"
        conn.sendall(head.encode() + body)
