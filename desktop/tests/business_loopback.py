# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

"""Сценарии переключений с реальными потоками и заданной доступностью локальных серверов."""

import json
import subprocess
import threading
import time
from contextlib import ExitStack, contextmanager
from queue import Queue

from managed_loopback import exchange, local_exits
from split_loopback import TESTS, connect, fake_ip


@contextmanager
def controller(api, *, recovery=False):
    """Запустить контроллер с реальным API. Ввод управляет только результатом измерения."""
    command = ["dotnet", str(TESTS), "--business-control", str(api["listen_port"])]
    if recovery:
        command.append("recovery")
    child = subprocess.Popen(
        command,
        stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True, encoding="utf-8", errors="replace"
    )
    lines = Queue()
    history = []

    def read():
        """Получать сообщения без блокировки при синхронном ожидании теста."""
        for line in child.stdout:
            lines.put(line.strip())
        lines.put(None)

    def send(command):
        """Отправить данные измерения в дочерний процесс."""
        child.stdin.write(command + "\n")
        child.stdin.flush()

    def wait(prefix):
        """Ограничить время ожидания и выдать последний набор событий при отказе."""
        deadline = time.monotonic() + 15
        while time.monotonic() < deadline:
            value = lines.get(timeout=15)
            assert value is not None, history
            history.append(value)
            if value.startswith(prefix):
                return
        raise AssertionError((prefix, history))

    reader = threading.Thread(target=read, daemon=True)
    reader.start()
    try:
        send(api["secret"])
        wait("ONLINE")
        yield send, wait
    finally:
        child.stdin.close()
        try:
            child.wait(timeout=8)
        except subprocess.TimeoutExpired:
            child.kill()
            child.wait(timeout=5)
            raise
        reader.join(timeout=3)
        assert child.returncode == 0


def check_limit(config):
    """Дождаться порога 48 байт, затем остановки обеих передач на 60 байтах и нового периода."""
    api = config["services"][0]
    with ExitStack() as stack:
        port, calls = stack.enter_context(local_exits(config, api))
        advance, wait = stack.enter_context(controller(api))

        def flow(domain):
            """Открыть соединение через тот же сервис, что при проверке отказов."""
            return stack.enter_context(connect(port, fake_ip(port, domain) + ":443"))

        video = flow("r1.googlevideo.com")
        direct = flow("files.youtube.com")
        one = flow("chatgpt.com")
        two = flow("api.openai.com")
        for sock in (one, two, one, two):
            assert exchange(sock) == b"out-paid"
        wait("warning paid/")
        assert exchange(video) == b"out-a" and exchange(direct) == b"direct"
        assert exchange(one) == b"out-paid"
        wait("CAPS paid")
        wait("ROUTE work stopped ")
        assert not exchange(one) and not exchange(two)
        assert exchange(video) == b"out-a" and exchange(direct) == b"direct"
        assert len(calls["out-paid"]) == 2
        advance("new-period")
        wait("ROUTE work paid ")
        resumed = flow("chatgpt.com")
        assert exchange(resumed) == b"out-paid"
        advance("storage-error")
        wait("CAPS paid")
        wait("ROUTE work stopped ")
        assert not exchange(resumed)
        assert exchange(video) == b"out-a" and exchange(direct) == b"direct"
        print("Archive error below limit: paid input closed without breaking other exits")
        print("Budget 80% -> 100%: both paid streams closed, other exits alive, next cycle reopened")


def check_backup_recovery():
    """Сохранить остановку «Видео» и вернуть отдельный маршрут с закрытого резерва на A."""
    request = ["dotnet", str(TESTS), "--business-config", "recovery"]
    config = json.loads(subprocess.check_output(request))
    api = config["services"][0]
    with ExitStack() as stack:
        port, calls = stack.enter_context(local_exits(config, api))
        set_delay, wait = stack.enter_context(controller(api, recovery=True))

        def flow(domain):
            """Открыть новое соединение, исключив повторное использование прежнего выхода."""
            return stack.enter_context(connect(port, fake_ip(port, domain) + ":443"))

        direct = flow("files.youtube.com")
        video = flow("r1.googlevideo.com")
        work = flow("chatgpt.com")
        assert exchange(video) == b"out-a"
        assert exchange(flow("fallback.test")) == b"out-a"
        assert exchange(direct) == b"direct"
        assert exchange(work) == b"out-paid"
        set_delay("a 0")
        wait("ROUTE video stopped ")
        wait("ROUTE reserve paid ")
        assert not exchange(video)
        assert not calls["out-b"]
        assert calls["out-paid"] == [b"chatgpt.com:443"]
        backup = flow("fallback.test")
        for sock in (work, backup, work, backup):
            assert exchange(sock) == b"out-paid"
        wait("CAPS paid")
        wait("ROUTE reserve stopped ")
        assert not exchange(backup) and not exchange(work)
        assert exchange(direct) == b"direct"
        set_delay("a 42")
        wait("ROUTE video a ")
        wait("ROUTE reserve a ")
        assert exchange(flow("irc-ws.chat.twitch.tv")) == b"out-a"
        assert exchange(flow("fallback.test")) == b"out-a"
        assert exchange(direct) == b"direct"
        assert calls["out-paid"] == [b"chatgpt.com:443", b"fallback.test:443"]
        print("Strict video held, authorised backup capped, both resumed on A, direct uninterrupted")


def main():
    """Проверить выбор, смену, остановку и восстановление для «Видео» и «Работы»."""
    config = json.loads(subprocess.check_output(["dotnet", str(TESTS), "--business-config"]))
    check_limit(json.loads(json.dumps(config)))
    check_backup_recovery()
    api = config["services"][0]
    with ExitStack() as stack:
        port, calls = stack.enter_context(local_exits(config, api))
        set_delay, wait = stack.enter_context(controller(api))

        def flow(domain):
            """Открыть новое соединение через виртуальный адрес для домена."""
            return stack.enter_context(connect(port, fake_ip(port, domain) + ":443"))

        video = flow("r1.googlevideo.com")
        work = flow("chatgpt.com")
        direct = flow("files.youtube.com")
        assert exchange(video) == b"out-a"
        assert exchange(work) == b"out-paid"
        assert exchange(direct) == b"direct"
        wait("observed video a r1.googlevideo.com")
        set_delay("route-lost")
        wait("DEGRADED")
        set_delay("route-back")
        wait("ONLINE")
        assert exchange(video) == b"out-a" and exchange(direct) == b"direct"
        print("Simulated OS route loss: no false online status, same selections after recovery")
        set_delay("a 0")
        wait("ROUTE video b ")
        assert not exchange(video)
        video = flow("irc-ws.chat.twitch.tv")
        assert exchange(video) == b"out-b" and exchange(work) == b"out-paid"
        set_delay("b 0")
        wait("ROUTE video stopped ")
        assert not exchange(video)
        assert exchange(direct) == b"direct" and exchange(work) == b"out-paid"
        set_delay("a 22")
        wait("ROUTE video a ")
        set_delay("paid 0")
        wait("ROUTE work stopped ")
        assert not exchange(work)
        assert exchange(flow("r2.googlevideo.com")) == b"out-a"
        assert exchange(flow("new.files.youtube.com")) == b"direct"
        assert calls["out-paid"] == [b"chatgpt.com:443"]
        set_delay("paid 15")
        wait("ROUTE work paid ")
        assert exchange(flow("api.openai.com")) == b"out-paid"
        print("Video A -> B -> stopped -> A, direct uninterrupted, paid stopped -> restored")


if __name__ == "__main__":
    main()
