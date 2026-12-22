using System;
using System.Diagnostics;
using System.IO;

namespace RelativeProxy
{
    internal static class ChromeLauncher
    {
        public static void StartWithoutQuic()
        {
            if (Program.Admin())
                throw new DisplayError("Запустите Desktop без прав администратора, чтобы открыть браузер.");

            // Chrome forwards new windows to an existing browser. Its network
            // switches only take effect when the first browser process starts.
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
                        // This process already exited.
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
