; SPDX-License-Identifier: GPL-3.0-or-later
; Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

; Версию и каталог проверенных файлов передаёт сценарий Package.ps1.
[Setup]
AppId={{86455E19-4090-434E-84BD-038E870ED4C8}
AppName=Relative Proxy Desktop
AppPublisher=Hippukki
AppCopyright=Copyright (C) 2026 Hippukki
AppPublisherURL=https://github.com/Hippukki/RelativeProxy
AppVersion={#AppVersion}
DefaultDirName={autopf}\Relative Proxy Desktop
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
OutputBaseFilename=RelativeProxyDesktop-{#AppVersion}-win-x64-Setup
UninstallDisplayIcon={app}\RelativeProxy.exe
Compression=lzma2
SolidCompression=yes
CloseApplications=no
RestartApplications=no
WizardStyle=modern

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"

[InstallDelete]
; Эти файлы поставлялись только с прежней сборкой .NET Framework.
Type: files; Name: "{app}\RelativeProxy.exe.config"
Type: files; Name: "{app}\bridge\RelativeProxy.RegionHost.exe.config"
Type: files; Name: "{app}\Microsoft.Bcl.AsyncInterfaces.dll"
Type: files; Name: "{app}\System.Net.Http.WinHttpHandler.dll"

[Files]
; Источник ограничен подготовленной переносимой сборкой.
Source: "{#PackageRoot}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\Relative Proxy Desktop"; Filename: "{app}\RelativeProxy.exe"; WorkingDir: "{app}"
