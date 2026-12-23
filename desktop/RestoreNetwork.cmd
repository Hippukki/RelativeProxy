@echo off
rem SPDX-License-Identifier: GPL-3.0-or-later
rem Copyright (C) 2026 Hippukki. GPL section 7 terms in NOTICE.txt.

rem Запросить подтверждение и снять блокировку Relative Proxy.
start "" "%~dp0RelativeProxy.exe" --recover
