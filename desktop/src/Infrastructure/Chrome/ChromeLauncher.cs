// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Diagnostics;
using System.IO;

namespace RelativeProxy
{
    /// <summary>
    /// Средство запуска Chrome с временными сетевыми параметрами.
    /// </summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    internal static class ChromeLauncher
    {
        /// <summary>
        /// Запустить Chrome с отключённым QUIC на время текущего сеанса.
        /// </summary>
        /// <remarks>Запуск доступен только без повышения прав и при закрытом браузере.</remarks>
        public static void StartWithoutQuic()
        {
            if (WindowsStartup.Admin())
                throw new DisplayError("Запустите Desktop без прав администратора, чтобы открыть браузер.");

            // Chrome читает сетевые параметры только при запуске первого процесса.
            if (RunningInCurrentSession())
                throw new DisplayError("Выберите «Выход» в меню Chrome и дождитесь завершения фоновых процессов. Затем повторите запуск.");

            var folders = new[]
            {
                Environment.SpecialFolder.ProgramFiles,
                Environment.SpecialFolder.ProgramFilesX86,
                Environment.SpecialFolder.LocalApplicationData
            };
            foreach (var folder in folders)
            {
                string root = Environment.GetFolderPath(folder);
                if (string.IsNullOrEmpty(root))
                    continue;

                string path = Path.Combine(root, @"Google\Chrome\Application\chrome.exe");
                if (!File.Exists(path))
                    continue;

                var start = new ProcessStartInfo(path, "--disable-quic")
                {
                    UseShellExecute = false,
                    WorkingDirectory = Path.GetDirectoryName(path)
                };
                Process.Start(start)?.Dispose();
                return;
            }

            throw new DisplayError("Chrome не найден в стандартных папках. Для проверки запустите chrome.exe с параметром --disable-quic.");
        }

        /// <summary>
        /// Найти процессы Chrome в текущем сеансе Windows.
        /// </summary>
        /// <returns>Истина, если браузер или его фоновые процессы ещё работают.</returns>
        static bool RunningInCurrentSession()
        {
            int session;
            using (var current = Process.GetCurrentProcess())
                session = current.SessionId;

            var browsers = Process.GetProcessesByName("chrome");
            try
            {
                foreach (var browser in browsers)
                {
                    try
                    {
                        if (browser.SessionId == session)
                            return true;
                    }
                    catch (InvalidOperationException)
                    {
                        // Процесс завершился после получения списка.
                    }
                }
                return false;
            }
            finally
            {
                foreach (var browser in browsers)
                    browser.Dispose();
            }
        }
    }
}
