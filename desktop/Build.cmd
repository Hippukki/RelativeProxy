@echo off
rem SPDX-License-Identifier: GPL-3.0-or-later
rem Copyright (C) 2026 Hippukki. GPL section 7 terms in NOTICE.txt.

rem Собрать клиент и мост Chrome, затем скопировать файлы в каталог запуска.
setlocal
cd /d "%~dp0"
echo Close Relative Proxy Desktop and Chrome before building.
dotnet build bridge\RegionHost.csproj -c Release -p:DebugType=None
if errorlevel 1 goto failed
dotnet build RelativeProxy.csproj -c Release -p:DebugType=None
if errorlevel 1 goto failed
copy /y "bridge\bin\Release\net48\RelativeProxy.RegionHost.exe" "bridge\RelativeProxy.RegionHost.exe" >nul
if errorlevel 1 goto failed
copy /y "bridge\bin\Release\net48\RelativeProxy.RegionHost.exe.config" "bridge\RelativeProxy.RegionHost.exe.config" >nul
if errorlevel 1 goto failed
copy /y "bin\Release\net48\RelativeProxy.exe" "RelativeProxy.exe" >nul
if errorlevel 1 goto failed
copy /y "bin\Release\net48\RelativeProxy.exe.config" "RelativeProxy.exe.config" >nul
if errorlevel 1 goto failed
for /f "usebackq delims=" %%f in ("packaging\runtime-files.txt") do (
    copy /y "bin\Release\net48\%%f" "%%f" >nul
    if errorlevel 1 goto failed
)
echo Built RelativeProxy.exe and bridge\RelativeProxy.RegionHost.exe.
pause
exit /b 0
:failed
echo Build or copy failed. Close the apps and check the messages above.
pause
exit /b 1
