# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

"""Проверка смены выходов и отказов на настоящем ядре, без TUN и изменения сети Windows."""

import base64
import json
import socket
import socketserver
import subprocess
import sys
import threading
import time
from contextlib import ExitStack, contextmanager
from pathlib import Path
from queue import Queue

from gateway import headers, serve
from split_loopback import ENGINE, TESTS, connect, fake_ip, resolve, running_engine
from split_resolver import ADDRESS, HOST, local_dns


class EchoExit(socketserver.BaseRequestHandler):
    """Тестовый CONNECT с меткой реального выхода и журналом имён в памяти."""

    def handle(self):
        """Отвечать на несколько сообщений в одном потоке до его закрытия селектором."""
        self.request.settimeout(8)
        try:
            target = headers(self.request).split(b" ", 2)[1]
            self.server.calls.append(target)
            self.request.sendall(b"HTTP/1.1 200 OK\r\n\r\n")
            while self.request.recv(4096):
                self.request.sendall(self.server.tag)
        except (OSError, EOFError):
            return


def exchange(stream):
    """Отправить пробную порцию данных и получить метку либо закрытие потока."""
    try:
        stream.sendall(b"1234")
        return stream.recv(32)
    except (ConnectionResetError, ConnectionAbortedError, BrokenPipeError):
        return b""


@contextmanager
def control(port, secret):
    """Передать ключ по stdin и получить подтверждения команд от клиента Desktop."""
    runner = ["dotnet", str(TESTS)]
    if "--net48" in sys.argv:
        runner = [str(Path(__file__).parent / "WinForms/bin/Release/net48/EditorTests.exe")]
    child = subprocess.Popen(
        runner + ["--managed-control", str(port)],
        stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True,
    )
    lines = Queue()
    closed = []

    def read():
        """Отделить события расхода от ответов на команды выбора сервера."""
        for line in child.stdout:
            if line.startswith("closed "):
                closed.append(line.strip())
            else:
                lines.put(line.strip())
        lines.put("end")

    def send(command, expected="ok"):
        """Дождаться ответа на одну команду в пределах срока выполнения теста."""
        child.stdin.write(command + "\n")
        child.stdin.flush()
        result = lines.get(timeout=10)
        assert result == expected, (expected, result)

    reader = threading.Thread(target=read, daemon=True)
    reader.start()
    try:
        send(secret, "ready")
        yield send, closed
    finally:
        child.stdin.close()
        try:
            child.wait(timeout=6)
        except subprocess.TimeoutExpired:
            child.kill()
            child.wait(timeout=5)
            raise
        reader.join(timeout=3)
        assert child.returncode == 0


@contextmanager
def local_exits(config, api, handler=EchoExit, **options):
    """Подменить только транспорт и DNS локальными приёмниками, сохранить правила и селекторы."""
    with ExitStack() as stack:
        with socket.socket() as test:
            test.bind((HOST, 0))
            port = test.getsockname()[1]
        config["services"] = [api]
        config["inbounds"][0] = dict(type="mixed", tag="tun-in", listen=HOST, listen_port=port)
        config["route"]["auto_detect_interface"] = False
        calls = {}
        for outbound in config["outbounds"]:
            tag = outbound["tag"]
            if not tag.startswith("out-") and tag != "direct":
                continue
            calls[tag] = []
            listener = stack.enter_context(serve(handler, calls=calls[tag], tag=tag.encode(), **options))
            outbound.clear()
            outbound.update(type="http", tag=tag, server=HOST, server_port=listener.server_address[1])
        dns = stack.enter_context(local_dns())
        config["dns"]["servers"] = [
            dns if server["tag"] == "remote" else server for server in config["dns"]["servers"]
        ]
        stack.enter_context(running_engine(config, port))
        yield port, calls


def select_test_routes(select):
    """Открыть разрешённые направления и проверить отказ при попытке изменить состав видео."""
    for key in ("paid", "a", "b"):
        select(f"cap-{key} out-{key}")
    select("via-work cap-paid")
    select("via-shared cap-paid")
    select("via-video cap-a")
    select("via-video cap-paid", "denied")
    select("via-video direct", "denied")


def check_domain_boundaries(open_flow):
    """Проверить адреса доставки, похожие домены и посторонние сервисы."""
    assert exchange(open_flow("notmedia.test")) == b"direct"
    assert exchange(open_flow("i.ytimg.com")) == b"out-a"
    assert exchange(open_flow("r1.googlevideo.com")) == b"out-a"
    assert exchange(open_flow("mail.google.com")) == b"direct"
    assert exchange(open_flow("notyoutube.com")) == b"direct"


def check_closed_flows(closed):
    """Дождаться финальных счётчиков двух платных потоков и сверить оба направления."""
    for _ in range(100):
        if sum(event.startswith("closed out-paid/cap-paid/") for event in closed) >= 2:
            break
        time.sleep(0.03)
    assert "closed out-paid/cap-paid/via-work 12 24" in closed, closed
    assert "closed out-paid/cap-paid/via-shared 4 8" in closed, closed


def probe_exit(probe, tag, target="one.one.one.one:443"):
    """Вернуть метку приёмника или отсутствие при отклонении служебного запроса ядром."""
    user = next(account for account in probe["users"] if account["username"] == tag)
    auth = base64.b64encode((tag + ":" + user["password"]).encode()).decode()
    with socket.create_connection((HOST, probe["listen_port"]), timeout=4) as sock:
        try:
            sock.sendall((f"CONNECT {target} HTTP/1.1\r\nHost: {target}\r\n"
                          f"Proxy-Authorization: Basic {auth}\r\n\r\n").encode())
            return exchange(sock) if b" 200 " in headers(sock) else None
        except (EOFError, ConnectionResetError, ConnectionAbortedError):
            return None


def check_probe_scope(probe, calls):
    """Проверить ограничение служебного входа конкретными узлами и портом 443."""
    assert probe_exit(probe, "cap-b") == b"out-b"
    assert not probe_exit(probe, "cap-b", "work.test:443")
    if any(user["username"] == "direct-ipv4" for user in probe["users"]):
        assert probe_exit(probe, "direct-ipv4") == b"direct"
        assert calls["direct"][-1] == b"1.1.1.1:443"
        count = len(calls["direct"])
        for target in ("work.test:443", "one.one.one.one:80", "get.geojs.io:443"):
            assert not probe_exit(probe, "direct-ipv4", target)
        assert len(calls["direct"]) == count


def check(config, api):
    """Проверить защиту выбора выходов командами реального API."""
    with ExitStack() as stack:
        port, calls = stack.enter_context(local_exits(config, api))
        select, closed = stack.enter_context(control(api["listen_port"], api["secret"]))

        def open_flow(name):
            """Создать поток, который останется открытым для следующей проверки."""
            return stack.enter_context(connect(port, name + ":443"))

        def blocked(name):
            """Отказ допустим как до ответа на CONNECT, так и при первой передаче."""
            with socket.create_connection((HOST, port), timeout=5) as conn:
                conn.sendall(f"CONNECT {name}:443 HTTP/1.1\r\nHost: {name}:443\r\n\r\n".encode())
                try:
                    return b" 200 " not in headers(conn) or not exchange(conn)
                except (EOFError, ConnectionResetError, ConnectionAbortedError):
                    return True

        select_test_routes(select)
        paid = open_flow("work.test")
        second = open_flow("other.test")
        video = open_flow(fake_ip(port, "delivery.media.test"))
        direct = open_flow("direct.media.test")
        assert list(map(exchange, (video, paid, second, direct))) == [
            b"out-a", b"out-paid", b"out-paid", b"direct"
        ]
        check_domain_boundaries(open_flow)
        select("via-video cap-b")
        assert not exchange(video)
        video = open_flow("live.test")
        assert exchange(open_flow("irc-ws.chat.twitch.tv")) == b"out-b"
        assert exchange(open_flow("delivery.ttvnw.net")) == b"out-b"
        assert exchange(video) == b"out-b" and exchange(paid) == b"out-paid"
        select("via-video stopped")
        assert not exchange(video) and blocked("live.test")
        assert blocked("r2.googlevideo.com") and blocked("www.twitch.tv")
        assert exchange(direct) == b"direct" and exchange(paid) == b"out-paid"
        select("via-video cap-a")
        select("cap-paid stopped")
        assert not exchange(paid) and not exchange(second)
        assert blocked("work.test")
        assert blocked("chatgpt.com")
        assert resolve(port, "cold.example") == (0, ADDRESS)
        assert exchange(open_flow("cold.example")) == b"direct"
        assert exchange(open_flow(fake_ip(port, "new.media.test"))) == b"out-a"
        assert exchange(open_flow(fake_ip(port, "r3.googlevideo.com"))) == b"out-a"
        assert exchange(direct) == b"direct"
        assert sorted(calls["out-paid"]) == [b"other.test:443", b"work.test:443"], calls["out-paid"]
        assert b"live.test:443" in calls["out-b"]
        assert b"delivery.media.test:443" in calls["out-a"]
        check_closed_flows(closed)
        select("cap-paid out-paid")
        assert exchange(open_flow("work.test")) == b"out-paid"
        check_probe_scope(config["inbounds"][1], calls)


def main():
    """Проверить синтаксис исходных настроек и реальные потоки на тестовых выходах."""
    probe = subprocess.check_output(["dotnet", str(TESTS), "--probe-config"])
    assert all(item["type"] != "tun" for item in json.loads(probe)["inbounds"])
    subprocess.run([str(ENGINE), "check", "-c", "stdin"], input=probe, check=True)
    windows = json.loads(subprocess.check_output(["dotnet", str(TESTS), "--managed-config"]))
    configs = [windows]
    if "--android-configs" in sys.argv:
        directory = Path(sys.argv[sys.argv.index("--android-configs") + 1])
        configs.append(json.loads((directory / "config-managed.json").read_text(encoding="utf-8")))
    for config in configs:
        subprocess.run([str(ENGINE), "check", "-c", "stdin"], input=json.dumps(config).encode(), check=True)
        check(config, windows["services"][0])
    print(f"Managed selectors, exit probes, cold DNS, active flow limits and recovery passed ({len(configs)} configurations)")


if __name__ == "__main__":
    main()
