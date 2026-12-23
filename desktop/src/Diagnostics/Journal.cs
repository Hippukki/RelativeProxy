using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;

namespace RelativeProxy
{
    /// <summary>
    /// Локальный журнал подключения с фоновой записью и ротацией.
    /// </summary>
    internal sealed class Journal : IDisposable
    {
        /// <summary>
        /// Размер одной части журнала по умолчанию в байтах.
        /// </summary>
        public const int LimitBytes = 256 * 1024;

        /// <summary>
        /// Число последних событий для окна журнала.
        /// </summary>
        const int DisplayCount = 100;

        /// <summary>
        /// Кодировка журнала без метки порядка байтов.
        /// </summary>
        static readonly Encoding Utf8 = new UTF8Encoding(false);

        /// <summary>
        /// Локальная папка журнала.
        /// </summary>
        readonly string directory;

        /// <summary>
        /// Путь к текущей части журнала.
        /// </summary>
        public readonly string FilePath;

        /// <summary>
        /// Путь к предыдущей части журнала.
        /// </summary>
        readonly string previous;

        /// <summary>
        /// Порог ротации в байтах.
        /// </summary>
        readonly int limit;

        /// <summary>
        /// Строки для показа в окне.
        /// </summary>
        readonly Queue<string> recent = new Queue<string>();

        /// <summary>
        /// Ограниченная очередь записей для диска.
        /// </summary>
        readonly BlockingCollection<string> pending = new BlockingCollection<string>(256);

        /// <summary>
        /// Поток последовательной записи событий.
        /// </summary>
        readonly Thread writer;

        /// <summary>
        /// Признак ошибки доступа к файлу.
        /// </summary>
        volatile bool failed;

        /// <summary>
        /// Признак потери записей при переполнении очереди.
        /// </summary>
        volatile bool dropped;

        /// <summary>
        /// Признак прекращения приёма событий.
        /// </summary>
        int disposed;

        /// <summary>
        /// Признак неполной записи журнала на диск.
        /// </summary>
        public bool Failed
        {
            get
            {
                return failed || dropped;
            }
        }

        /// <summary>
        /// Найти папку журналов текущего пользователя.
        /// </summary>
        /// <returns>Локальный путь или <see langword="null"/> при недоступности профиля.</returns>
        public static string DefaultDirectory()
        {
            try
            {
                var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                return string.IsNullOrEmpty(root) ? null : Path.Combine(root, "RelativeProxy", "Logs");
            }
            catch { return null; }
        }

        /// <summary>
        /// Подготовить очередь и запустить поток записи.
        /// </summary>
        /// <param name="folder">Папка журналов.</param>
        /// <param name="bytes">Порог ротации в байтах.</param>
        public Journal(string folder, int bytes = LimitBytes)
        {
            directory = folder;
            limit = bytes;
            try
            {
                if (string.IsNullOrEmpty(directory) || !Path.IsPathRooted(directory))
                {
                    failed = true;
                    return;
                }
                FilePath = Path.Combine(directory, "relative-proxy.log");
                previous = Path.Combine(directory, "relative-proxy.previous.log");
                writer = new Thread(WriteLoop) { Name = "Relative Proxy local events", IsBackground = true };
                writer.Start();
            }
            catch { failed = true; }
        }

        /// <summary>
        /// Записать событие без дополнительных полей.
        /// </summary>
        /// <param name="id">Код события.</param>
        public void Add(EventId id)
        {
            Add(new Diagnostic(id));
        }

        /// <summary>
        /// Записать безопасную категорию ошибки.
        /// </summary>
        /// <param name="ex">Перехваченное исключение.</param>
        public void Error(Exception ex)
        {
            Add(Diagnostic.FromException(ex));
        }

        /// <summary>
        /// Показать событие в журнале и поставить его в очередь записи.
        /// </summary>
        /// <param name="item">Событие с числовыми параметрами.</param>
        public void Add(Diagnostic item)
        {
            if (Volatile.Read(ref disposed) != 0 || !Enum.IsDefined(typeof(EventId), item.Id))
                return;
            var line = item.Format(DateTime.UtcNow);
            if (item.Id == EventId.AppStart)
                line += " app=0.6.2 engine=1.14.10";
            lock (recent)
            {
                if (recent.Count >= DisplayCount)
                    recent.Dequeue();
                recent.Enqueue(line);
            }
            if (writer == null)
                return;
            try
            {
                if (!pending.TryAdd(line))
                    dropped = true;
            }
            catch (InvalidOperationException) { dropped = true; }
        }

        /// <summary>
        /// Собрать последние события для просмотра.
        /// </summary>
        /// <returns>Строки в хронологическом порядке.</returns>
        public string Snapshot()
        {
            lock (recent)
                return string.Join("\r\n", recent.ToArray());
        }

        /// <summary>
        /// Проверить отсутствие точек повторного анализа.
        /// </summary>
        /// <param name="path">Проверяемый путь.</param>
        static void DenyLink(string path)
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Unexpected link");
        }

        /// <summary>
        /// Записывать поступающие события и заменять предыдущую часть при ротации.
        /// </summary>
        void WriteLoop()
        {
            foreach (var line in pending.GetConsumingEnumerable())
            {
                try
                {
                    if (directory.StartsWith(@"\\", StringComparison.Ordinal))
                        throw new IOException("Local folder required");
                    Directory.CreateDirectory(directory);
                    DenyLink(directory);
                    var parent = Directory.GetParent(directory);
                    if (parent != null)
                        DenyLink(parent.FullName);
                    var bytes = Utf8.GetBytes(line + "\r\n");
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
                catch { failed = true; } // Сбой диска не должен прерывать работу сетевой защиты.
            }
        }

        /// <summary>
        /// Завершить очередь и ограничить время ожидания записи.
        /// </summary>
        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0)
                return;
            pending.CompleteAdding();
            if (writer == null || !writer.IsAlive || writer.Join(500))
                pending.Dispose();
        }
    }
}
