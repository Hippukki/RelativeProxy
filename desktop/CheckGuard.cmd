@echo off
rem SPDX-License-Identifier: GPL-3.0-or-later
rem Copyright (C) 2026 Hippukki. GPL section 7 terms in NOTICE.txt.

rem Проверить фильтры Windows и отменить тестовые изменения.
start "" "%~dp0RelativeProxy.exe" --check-guard
