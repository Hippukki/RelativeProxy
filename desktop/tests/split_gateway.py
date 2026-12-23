# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

"""Приёмники CONNECT для сравнения прямого и проксируемого маршрутов."""

import secrets
import socketserver
from contextlib import contextmanager

from gateway import headers, serve
from split_resolver import ADDRESS, ADDRESS6, HOST

PAGE_HOST = "site-" + secrets.token_hex(8) + ".example"


class SplitGateway(socketserver.BaseRequestHandler):
    """Обработчик CONNECT, отклоняющий числовые адреса на маршруте через прокси."""

    def handle(self):
        """Запомнить назначение запроса и воспроизвести ответ выбранного маршрута."""
        target = headers(self.request).split(b" ", 2)[1].decode("ascii")
        self.server.calls.put((self.server.route, target))
        if self.server.route == "proxy" and target in (ADDRESS + ":443", f"[{ADDRESS6}]:443"):
            self.request.sendall(b"HTTP/1.1 502 Bad Gateway\r\nContent-Length: 0\r\n\r\n")
            return

        self.request.sendall(b"HTTP/1.1 200 Connection established\r\n\r\n")
        self.request.settimeout(4)
        if target == PAGE_HOST + ":443":
            self.answer_page()
        elif self.request.recv(4096):
            self.request.sendall(b"accepted")

    def answer_page(self):
        """Ответить на HTTPS-запрос страницы или её значка через открытый туннель."""
        with self.server.tls.wrap_socket(self.request, server_side=True) as tls:
            method, path, _ = headers(tls).split(b" ", 2)
            assert method == b"GET" and path in (b"/", b"/favicon.ico")
            header = f"HTTP/1.1 200 OK\r\nConnection: close\r\nContent-Length: {len(path)}\r\n\r\n"
            tls.sendall(header.encode("ascii") + path)


@contextmanager
def gateway(route, calls, tls):
    """Запустить приёмник route и вернуть настройки для ядра.

    calls хранит назначения запросов, tls обслуживает тестовую страницу.
    """
    with serve(SplitGateway, route=route, calls=calls, tls=tls) as server:
        yield dict(type="http", tag=route, server=HOST, server_port=server.server_address[1])
