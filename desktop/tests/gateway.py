# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

"""Общие операции локальных серверов для тестов CONNECT и проверки выхода."""

import socketserver
import threading
from contextlib import contextmanager


class Gateway(socketserver.ThreadingTCPServer):
    """Многопоточный TCP-сервер с фоновыми обработчиками тестовых запросов."""

    daemon_threads = True
    allow_reuse_address = True


@contextmanager
def serve(handler, **settings):
    """Запустить обработчик на свободном локальном порту до выхода из блока.

    handler задаёт класс обработчика, settings передаёт ему параметры сценария.
    Сервер доступен в блоке для проверки полученных запросов.
    """
    with Gateway(("127.0.0.1", 0), handler) as server:
        for name, value in settings.items():
            setattr(server, name, value)
        worker = threading.Thread(target=server.serve_forever, daemon=True)
        worker.start()
        try:
            yield server
        finally:
            server.shutdown()
            worker.join()


def readn(sock, size):
    """Прочитать ровно size байтов из sock или сообщить о разрыве соединения."""
    data = bytearray()
    while len(data) < size:
        chunk = sock.recv(size - len(data))
        if not chunk:
            raise EOFError
        data.extend(chunk)
    return bytes(data)


def headers(sock):
    """Прочитать ограниченный блок заголовков HTTP из sock, сохранив тело в потоке."""
    data = bytearray()
    while not data.endswith(b"\r\n\r\n"):
        if len(data) > 8192:
            raise ValueError("Слишком длинные заголовки")
        data.extend(readn(sock, 1))
    return bytes(data)
