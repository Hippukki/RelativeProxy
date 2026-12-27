@echo off
rem SPDX-License-Identifier: GPL-3.0-or-later
rem Copyright (C) 2026 Hippukki. GPL section 7 terms in NOTICE.txt.

rem Собрать клиент и мост Chrome, затем скопировать файлы в каталог запуска.
setlocal
cd /d "%~dp0"
echo Close Relative Proxy Desktop and Chrome before building.
dotnet build bridge\RegionHost.csproj -c Release -p:DebugType=None -p:RestoreLockedMode=true
if errorlevel 1 goto failed
dotnet build src\Desktop\RelativeProxy.Desktop.csproj -c Release -p:DebugType=None -p:RestoreLockedMode=true
if errorlevel 1 goto failed
set "bin=bin\Release\net10.0-windows\win-x64"
for %%f in (RelativeProxy.RegionHost.exe RelativeProxy.RegionHost.dll RelativeProxy.RegionHost.runtimeconfig.json RelativeProxy.RegionHost.deps.json) do (
    copy /y "bridge\%bin%\%%f" "bridge\%%f" >nul
    if errorlevel 1 goto failed
)
for %%f in (RelativeProxy.exe RelativeProxy.runtimeconfig.json RelativeProxy.deps.json) do (
    copy /y "src\Desktop\%bin%\%%f" ".\" >nul
    if errorlevel 1 goto failed
)
copy /y "src\Desktop\%bin%\*.dll" ".\" >nul
if errorlevel 1 goto failed
echo Built RelativeProxy.exe and bridge\RelativeProxy.RegionHost.exe.
if not defined CI pause
exit /b 0
:failed
echo Build or copy failed. Close the apps and check the messages above.
if not defined CI pause
exit /b 1
