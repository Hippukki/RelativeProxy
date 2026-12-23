# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

"""Вложенный TLS для имитации DNS через HTTPS внутри прокси."""

import ssl


class NestedTLS:
    """Серверный поток TLS поверх уже открытого соединения CONNECT."""

    def __init__(self, outer, context):
        """Согласовать внутренний TLS через сокет outer с настройками context."""
        self.outer = outer
        self.incoming = ssl.MemoryBIO()
        self.outgoing = ssl.MemoryBIO()
        self.tls = context.wrap_bio(self.incoming, self.outgoing, server_side=True)
        self.exchange(self.tls.do_handshake)

    def flush(self):
        """Передать накопленные записи TLS во внешнее соединение."""
        if self.outgoing.pending:
            self.outer.sendall(self.outgoing.read())

    def exchange(self, operation):
        """Выполнить операцию TLS, пополняя входной буфер по запросу.

        Вернуть результат operation после отправки исходящих записей.
        """
        while True:
            try:
                result = operation()
                self.flush()
                return result
            except ssl.SSLWantReadError:
                self.flush()
                data = self.outer.recv(16384)
                if not data:
                    raise EOFError
                self.incoming.write(data)

    def recv(self, size):
        """Получить до size байтов расшифрованного сообщения."""
        return self.exchange(lambda: self.tls.read(size))

    def sendall(self, data):
        """Передать все байты data с учётом частичной записи TLS."""
        while data:
            written = self.exchange(lambda: self.tls.write(data))
            data = data[written:]

    def close(self):
        """Отправить остаток буфера и закрыть внешний сокет."""
        self.flush()
        self.outer.close()
