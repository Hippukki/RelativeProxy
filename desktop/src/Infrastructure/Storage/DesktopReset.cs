// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace RelativeProxy;

/// <summary>
/// Локальные данные Desktop в текущей учётной записи. Сброс выполняется после закрытия писателей.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class DesktopReset
{
    /// <summary>
    /// Сбросить сохранённые настройки и исключить повторный импорт старых профилей при запуске.
    /// </summary>
    /// <returns>Имена хранилищ, которые не удалось полностью очистить.</returns>
    public static string[] Run()
    {
        using var session = new Exclusive();
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!Path.IsPathFullyQualified(local)) throw new IOException();
        var files = Files(Path.Combine(local, "RelativeProxy")).ToArray();
        var keys = Credentials.SavedKeys();
        var failed = new HashSet<string>();
        void Remove(string category, Action remove)
        {
            try { remove(); }
            catch (Exception) { failed.Add(category); }
        }

        Remove("Автозапуск", () => WindowsStartup.Auto = false);
        Remove("Связь с Chrome", ChromeRegion.Unregister);
        Remove("Прежние настройки", () =>
        {
            using var legacy = Registry.CurrentUser.OpenSubKey(UserSettings.Path, true);
            legacy?.DeleteValue("Profile", false);
            legacy?.DeleteValue("Routes", false);
        });
        foreach (var key in keys)
            Remove("Записи входа", () => Credentials.Forget(key));
        foreach (var file in files)
            Remove("Локальные файлы", () => File.Delete(file));
        return failed.ToArray();
    }

    /// <summary>
    /// Перечислить известные форматы Desktop, включая временные файлы прерванной записи.
    /// Произвольные экспорты и вложенные каталоги остаются у пользователя.
    /// </summary>
    /// <param name="root">Каталог RelativeProxy в локальных данных пользователя.</param>
    /// <returns>Проверенные пути без перехода по ссылкам.</returns>
    internal static IEnumerable<string> Files(string root)
    {
        const string protectedSuffix = @"\.dpapi(?:\.[0-9a-f]{32}\.new)?";
        if (!IsDirectory(root)) yield break;
        foreach (var (folder, pattern) in new[]
        {
            ("", @"(?:client\.v2|subscriptions\.key)" + protectedSuffix),
            ("Traffic", "[0-9]{8}" + protectedSuffix),
            ("Logs", @"relative-proxy(?:\.previous)?\.log"),
            ("catalog", @"(?:state\.json|[0-9]{14}-[a-f0-9]{64}\.yml)(?:\.tmp)?")
        })
        {
            var directory = Path.Combine(root, folder);
            if (!IsDirectory(directory)) continue;
            var names = new Regex(@"\A" + pattern + @"\z", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            foreach (var path in Directory.EnumerateFiles(directory))
                if (names.IsMatch(Path.GetFileName(path)))
                {
                    if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new IOException();
                    yield return path;
                }
        }
    }

    /// <summary>
    /// Отличить ещё не созданное хранилище от недоступного или перенаправленного.
    /// </summary>
    /// <param name="path">Проверяемый каталог.</param>
    /// <returns>Каталог существует и доступен напрямую.</returns>
    private static bool IsDirectory(string path)
    {
        FileAttributes attributes;
        try { attributes = File.GetAttributes(path); }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
        if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != FileAttributes.Directory)
            throw new IOException();
        return true;
    }
}
