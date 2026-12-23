# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

"""Локальный DNS для проверки виртуальных адресов и исключений маршрутизации."""

import ipaddress
import socketserver
import struct
import threading
from contextlib import contextmanager

HOST = "127.0.0.1"
ADDRESS = "192.0.2.9"
ADDRESS6 = "2001:db8::9"


class Resolver(socketserver.BaseRequestHandler):
    """Обработчик тестовых ответов A, AAAA, NODATA и NXDOMAIN без внешнего DNS."""

    def handle(self):
        """Вернуть ответ для общего, частного или отсутствующего адреса."""
        packet, sock = self.request
        end = packet.index(b"\0", 12) + 5
        question = packet[12:end]
        qtype, = struct.unpack(">H", question[-4:-2])
        nxdomain = question.startswith(b"\x07missing")
        empty = question.startswith(b"\x02v4") and qtype == 28
        answer = b""
        if not (empty or nxdomain):
            answer = self.address_record(qtype, question.startswith(b"\x03lan"))
        flags = 0x8183 if nxdomain else 0x8180
        header = packet[:2] + struct.pack(">5H", flags, 1, int(bool(answer)), 0, 0)
        sock.sendto(header + question + answer, self.client_address)

    @staticmethod
    def address_record(qtype, private):
        """Собрать запись типа qtype с частным адресом при установленном private."""
        if qtype == 28:
            address = "fd00::9" if private else ADDRESS6
        else:
            address = "10.0.0.9" if private else ADDRESS
        data = ipaddress.ip_address(address).packed
        return struct.pack(">HHHIH", 0xC00C, qtype, 1, 60, len(data)) + data


@contextmanager
def local_dns():
    """Запустить локальный DNS и вернуть его настройки для sing-box на время теста."""
    with socketserver.UDPServer((HOST, 0), Resolver) as server:
        worker = threading.Thread(target=server.serve_forever, daemon=True)
        worker.start()
        try:
            yield dict(type="udp", tag="remote", server=HOST, server_port=server.server_address[1])
        finally:
            server.shutdown()
            worker.join()
