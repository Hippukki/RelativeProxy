// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace RelativeProxy
{
    /// <summary>
    /// Фоновый обработчик записи, ротации и экспорта журнала.
    /// </summary>
    internal sealed class RotatingLog : IDisposable
    {
        /// <summary>
        /// Кодировка UTF-8 без метки порядка байтов.
        /// </summary>
        static readonly Encoding Utf8 = new UTF8Encoding(false);

        /// <summary>
        /// Локальный каталог журналов.
        /// </summary>
        readonly string directory;

        /// <summary>
        /// Путь к предыдущей части журнала.
        /// </summary>
        readonly string previous;

        /// <summary>
        /// Путь к текущей части журнала.
        /// </summary>
        public readonly string FilePath;

        /// <summary>
        /// Порог ротации в байтах.
        /// </summary>
        readonly int limit;

        /// <summary>
        /// Общая очередь записи и получения снимков.
        /// </summary>
        readonly BlockingCollection<Action> pending = new BlockingCollection<Action>(8192);

        /// <summary>
        /// Поток последовательной обработки очереди.
        /// </summary>
        readonly Thread writer;

        /// <summary>
        /// Признак сбоя записи.
        /// </summary>
        volatile bool failed;

        /// <summary>
        /// Флаг однократного завершения очереди.
        /// </summary>
        int disposed;

        /// <summary>
        /// Число событий, пропущенных при переполнении очереди.
        /// </summary>
        int dropped;

        /// <summary>
        /// Признак неполной записи журнала.
        /// </summary>
        public bool Failed => failed;

        /// <summary>
        /// Поток больше не может создать файл журнала после очистки.
        /// </summary>
        internal bool WriterStopped => writer == null || !writer.IsAlive;

        /// <summary>
        /// Подготовить каталог и поток обслуживания журнала.
        /// </summary>
        /// <param name="folder">Локальная папка для файлов.</param>
        /// <param name="bytes">Предельный размер части в байтах.</param>
        public RotatingLog(string folder, int bytes)
        {
            directory = folder;
            limit = bytes;
            try
            {
                if (string.IsNullOrEmpty(directory) || !Path.IsPathRooted(directory) ||
                    directory.StartsWith(@"\\", StringComparison.Ordinal))
                    throw new IOException("Missing local journal directory");
                FilePath = Path.Combine(directory, "relative-proxy.log");
                previous = Path.Combine(directory, "relative-proxy.previous.log");
                writer = new Thread(WriteLoop) { Name = "Relative Proxy journal", IsBackground = true };
                writer.Start();
            }
            catch { failed = true; }
        }

        /// <summary>
        /// Поставить действие в очередь без блокировки вызывающего потока.
        /// </summary>
        /// <param name="action">Операция с файлами журнала.</param>
        /// <returns>Истина при успешном добавлении.</returns>
        bool Enqueue(Action action)
        {
            if (writer == null || Volatile.Read(ref disposed) != 0)
                return false;
            try
            { return pending.TryAdd(action); }
            catch (InvalidOperationException) { return false; }
        }

        /// <summary>
        /// Поставить строку в очередь и учесть возможную потерю записи.
        /// </summary>
        /// <param name="line">Проверенная строка с идентификатором сеанса.</param>
        public void Append(string line)
        {
            if (!Enqueue(() => Write(line)))
            {
                failed = true;
                Interlocked.Increment(ref dropped);
            }
        }

        /// <summary>
        /// Проверить отсутствие точки повторного анализа.
        /// </summary>
        /// <param name="path">Путь к файлу или каталогу.</param>
        static void DenyLink(string path)
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Unexpected link");
        }

        /// <summary>
        /// Создать каталог и проверить пути перед обращением к журналу.
        /// </summary>
        void CheckDirectory()
        {
            Directory.CreateDirectory(directory);
            DenyLink(directory);
            var parent = Directory.GetParent(directory);
            if (parent != null)
                DenyLink(parent.FullName);
        }

        /// <summary>
        /// Обрабатывать очередь до завершения записи.
        /// </summary>
        void WriteLoop()
        {
            foreach (var action in pending.GetConsumingEnumerable())
            {
                try
                { action(); }
                catch { failed = true; }
            }
        }

        /// <summary>
        /// Выполнить ротацию при необходимости и записать событие.
        /// </summary>
        /// <param name="line">Строка события.</param>
        void Write(string line)
        {
            CheckDirectory();
            int lost = Interlocked.Exchange(ref dropped, 0);
            var overflow = lost == 0 ? "" : DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss.fff'Z' ", CultureInfo.InvariantCulture)
                + "WARNING event=LogOverflow count=" + lost.ToString(CultureInfo.InvariantCulture) + "\r\n";
            var bytes = Utf8.GetBytes(overflow + line + "\r\n");
            if (File.Exists(FilePath))
            {
                DenyLink(FilePath);
                if (new FileInfo(FilePath).Length + bytes.Length > limit)
                {
                    if (File.Exists(previous))
                    {
                        DenyLink(previous);
                        File.Delete(previous);
                    }
                    File.Move(FilePath, previous);
                }
            }
            using (var file = new FileStream(FilePath, FileMode.Append, FileAccess.Write, FileShare.Read))
                file.Write(bytes, 0, bytes.Length);
        }

        /// <summary>
        /// Считать предыдущую и текущую части после завершения ожидающих записей.
        /// </summary>
        /// <returns>Содержимое журнала в порядке записи.</returns>
        byte[] ReadSnapshot()
        {
            CheckDirectory();
            using (var output = new MemoryStream())
            {
                foreach (var part in new[] { previous, FilePath })
                {
                    if (!File.Exists(part))
                        continue;
                    DenyLink(part);
                    using (var input = File.OpenRead(part))
                    {
                        if (input.Length > limit)
                            throw new IOException("Unexpected journal size");
                        input.CopyTo(output);
                    }
                }
                if (output.Length == 0)
                    throw new IOException("No records");
                return output.ToArray();
            }
        }

        /// <summary>
        /// Записать снимок в выбранный файл вне очереди журнала.
        /// </summary>
        /// <remarks>Медленная запись на внешний диск не задерживает поступающие события.</remarks>
        /// <param name="destination">Путь для экспорта.</param>
        /// <returns>Полный путь к записанному файлу.</returns>
        public async Task<string> ExportAsync(string destination)
        {
            var path = Path.GetFullPath(destination);
            if (string.Equals(path, FilePath, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(path, previous, StringComparison.OrdinalIgnoreCase))
                throw new IOException("Cannot overwrite the live journal");

            var snapshot = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
            if (!Enqueue(() =>
            {
                try
                {
                    snapshot.SetResult(ReadSnapshot());
                }
                catch (Exception ex) { snapshot.SetException(ex); }
            }))
                throw new IOException("Journal unavailable");

            var bytes = await snapshot.Task.ConfigureAwait(false);
            using (var export = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 4096, true))
                await export.WriteAsync(bytes, 0, bytes.Length).ConfigureAwait(false);
            return path;
        }

        /// <summary>
        /// Закрыть очередь и дождаться потока записи с ограничением времени.
        /// </summary>
        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0)
                return;
            pending.CompleteAdding();
            if (WriterStopped || writer.Join(1500))
                pending.Dispose();
        }
    }
}
