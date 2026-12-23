# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

"""Подготовить или применить правила GitHub для открытого RelativeProxy без смены видимости."""

import argparse
import base64
import json
import subprocess

REPOSITORY = "Hippukki/RelativeProxy"
OWNER = {"actor_type": "User", "actor_id": 64259842}
GITHUB_ACTIONS = 15368


def rulesets():
    """Разделить обязательные для всех проверки, ревью владельца и выпуск по тегу."""
    main = {"ref_name": {"include": ["refs/heads/main"], "exclude": []}}
    pull_request = {
        "required_approving_review_count": 0,
        "require_code_owner_review": False,
        "dismiss_stale_reviews_on_push": False,
        "require_last_push_approval": False,
        "required_review_thread_resolution": False,
    }
    return [
        {
            "name": "Relative Proxy - main",
            "target": "branch",
            "enforcement": "active",
            "conditions": main,
            "bypass_actors": [],
            "rules": [
                {"type": "deletion"},
                {"type": "non_fast_forward"},
                {"type": "pull_request", "parameters": pull_request},
                {
                    "type": "required_status_checks",
                    "parameters": {
                        "strict_required_status_checks_policy": True,
                        "required_status_checks": [
                            {"context": job, "integration_id": GITHUB_ACTIONS}
                            for job in ("desktop", "android")
                        ],
                    },
                },
            ],
        },
        {
            "name": "Relative Proxy - owner review",
            "target": "branch",
            "enforcement": "active",
            "conditions": main,
            "bypass_actors": [{**OWNER, "bypass_mode": "pull_request"}],
            "rules": [
                {
                    "type": "pull_request",
                    "parameters": {
                        **pull_request,
                        "required_approving_review_count": 1,
                        "require_code_owner_review": True,
                        "dismiss_stale_reviews_on_push": True,
                    },
                },
            ],
        },
        {
            "name": "Relative Proxy - release tags",
            "target": "tag",
            "enforcement": "active",
            "conditions": {"ref_name": {"include": ["refs/tags/v*.*.*"], "exclude": []}},
            "bypass_actors": [{**OWNER, "bypass_mode": "always"}],
            "rules": [{"type": kind} for kind in ("creation", "update", "deletion")],
        },
    ]


def api(path="", method="GET", body=None):
    """Вызвать GitHub API от имени пользователя gh и прочитать ответ, если он есть."""
    endpoint = f"repos/{REPOSITORY}" + (f"/{path}" if path else "")
    command = [
        "gh", "api", "--hostname", "github.com",
        "-H", "X-GitHub-Api-Version: 2026-03-10",
        "--method", method, endpoint,
    ]
    if body is not None:
        command.extend(["--input", "-"])
    result = subprocess.check_output(command, input=json.dumps(body).encode() if body is not None else None)
    return json.loads(result) if result else None


def matches(actual, expected):
    """Сравнить настройки без учёта порядка правил и служебных полей ответа API."""
    if isinstance(expected, dict):
        return isinstance(actual, dict) and all(matches(actual.get(k), v) for k, v in expected.items())
    if isinstance(expected, list):
        return isinstance(actual, list) and len(actual) == len(expected) and all(
            any(matches(item, spec) for item in actual) for spec in expected
        )
    return actual == expected


def apply():
    """Создать недостающие правила и включить защиту публичных обращений и сборок."""
    repo = api()
    if repo["full_name"] != REPOSITORY or repo["owner"]["id"] != OWNER["actor_id"]:
        raise SystemExit("Проверьте владельца репозитория.")
    if repo["visibility"] != "public" or not repo["permissions"]["admin"]:
        raise SystemExit("Нужны открытый репозиторий и права администратора. Настройки не изменены.")
    owners = api("contents/.github/CODEOWNERS?ref=main")
    if base64.b64decode(owners["content"]).strip() != b"* @Hippukki":
        raise SystemExit("Проверьте CODEOWNERS в main перед включением обязательного ревью.")

    existing = {item["name"]: item["id"] for item in api("rulesets?per_page=100")}
    for spec in rulesets():
        name = spec["name"]
        rule_id = existing.get(name)
        if rule_id is None:
            rule_id = api("rulesets", "POST", spec)["id"]
        if not matches(api(f"rulesets/{rule_id}"), spec):
            raise SystemExit(f"Проверьте отличия в Settings → Rules → Rulesets → {name}.")
        print(f"Проверено — {name}")

    approval_path = "actions/permissions/fork-pr-contributor-approval"
    approval = {"approval_policy": "all_external_contributors"}
    security = {
        "security_and_analysis": {
            "secret_scanning": {"status": "enabled"},
            "secret_scanning_push_protection": {"status": "enabled"},
        }
    }
    api(approval_path, "PUT", approval)
    api("private-vulnerability-reporting", "PUT")
    api(method="PATCH", body=security)
    if not matches(api(approval_path), approval) or not api("private-vulnerability-reporting")["enabled"]:
        raise SystemExit("Проверьте допуск внешних запусков Actions и закрытые отчёты об уязвимостях.")
    if not matches(api(), security):
        raise SystemExit("Проверьте поиск секретов и защиту при отправке изменений в настройках GitHub.")
    print("Включены проверка запусков из форков, закрытые отчёты об уязвимостях и защита от публикации секретов.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--apply", action="store_true", help="применить настройки к публичному Hippukki/RelativeProxy")
    if parser.parse_args().apply:
        apply()
    else:
        print(json.dumps(rulesets(), indent=2))
