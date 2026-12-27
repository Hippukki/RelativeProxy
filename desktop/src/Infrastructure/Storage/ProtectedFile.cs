// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.IO;
using System.Security.Cryptography;

namespace RelativeProxy
{
    /// <summary>
    /// Атомарная замена файлов текущего пользователя, защищённых DPAPI.
    /// </summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    internal sealed class ProtectedFile
    {
        /// <summary>
        /// Полный путь к зашифрованному файлу.
        /// </summary>
        readonly string file;

        /// <summary>
        /// Выбрать локальный файл приложения в профиле пользователя.
        /// </summary>
        /// <param name="name">Имя локального файла.</param>
        public ProtectedFile(string name)
        {
            file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "RelativeProxy", name);
        }

        /// <summary>
        /// Загрузить расшифрованные байты. Только отсутствие файла разрешает первоначальную миграцию.
        /// </summary>
        /// <returns>Содержимое после расшифровки либо отсутствие файла.</returns>
        public byte[] Read()
        {
            byte[] data;
            try
            {
                using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                {
                    if (stream.Length < 1 || stream.Length > SettingsCodec.MaxBytes + 65536)
                        throw new InvalidDataException("Settings size");
                    using (var input = new BinaryReader(stream))
                        data = input.ReadBytes((int)stream.Length);
                }
            }
            catch (FileNotFoundException) { return null; }
            catch (DirectoryNotFoundException) { return null; }
            return ProtectedData.Unprotect(data, null, DataProtectionScope.CurrentUser);
        }

        /// <summary>
        /// Записать зашифрованный снимок на тот же том и заменить файл только после сброса на диск.
        /// </summary>
        /// <param name="data">Незашифрованные байты, которые остаются у вызывающего кода.</param>
        public void Write(byte[] data)
        {
            var encrypted = ProtectedData.Protect(data, null, DataProtectionScope.CurrentUser);
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            string temp = file + "." + Guid.NewGuid().ToString("N") + ".new";
            try
            {
                using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    output.Write(encrypted, 0, encrypted.Length);
                    output.Flush(true);
                }
                if (File.Exists(file))
                    File.Replace(temp, file, null);
                else
                    File.Move(temp, file);
            }
            finally
            {
                if (File.Exists(temp))
                    File.Delete(temp);
            }
        }
    }
}
