// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace RelativeProxy
{
    /// <summary>
    /// Журнал клиентских и сетевых событий текущего подключения.
    /// </summary>
    /// <remarks>Только процесс интерфейса записывает журнал на диск.</remarks>
    internal sealed class Journal : IDisposable
    {
        /// <summary>
        /// Предельный размер одной части журнала в байтах.
        /// </summary>
        public const int LimitBytes = 4 * 1024 * 1024;

        /// <summary>
        /// Количество последних событий в окне.
        /// </summary>
        public const int DisplayCount = 300;

        /// <summary>
        /// События для просмотра в порядке поступления.
        /// </summary>
        readonly Queue<string> recent = new Queue<string>();

        /// <summary>
        /// Порядковый номер последней принятой записи за время работы клиента.
        /// </summary>
        long revision;

        /// <summary>
        /// Фоновая запись, ротация и экспорт журнала.
        /// </summary>
        readonly RotatingLog file;

        /// <summary>
        /// Идентификатор текущего сеанса.
        /// </summary>
        string session = NewSession();

        /// <summary>
        /// Число успешных проверок связи.
        /// </summary>
        int passed;

        /// <summary>
        /// Число неудачных проверок без учёта ожидания маршрутов.
        /// </summary>
        int failed;

        /// <summary>
        /// Признак завершения приёма событий.
        /// </summary>
        bool disposed;

        /// <summary>
        /// Путь к текущей части журнала.
        /// </summary>
        public string FilePath => file.FilePath;

        /// <summary>
        /// Признак неполной записи событий на диск.
        /// </summary>
        public bool Failed => file.Failed;

        /// <summary>
        /// Журнал перестал принимать события и завершил фоновую запись на диск.
        /// </summary>
        internal bool Closed => disposed && file.WriterStopped;

        /// <summary>
        /// Создать идентификатор сеанса.
        /// </summary>
        /// <returns>Случайная строка из двенадцати шестнадцатеричных цифр.</returns>
        static string NewSession() => Guid.NewGuid().ToString("N").Substring(0, 12);

        /// <summary>
        /// Найти каталог журналов текущего пользователя.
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
        /// Открыть журнал и запустить фоновую запись.
        /// </summary>
        /// <param name="folder">Локальная папка журнала.</param>
        /// <param name="bytes">Порог ротации в байтах.</param>
        public Journal(string folder, int bytes = LimitBytes)
        {
            file = new RotatingLog(folder, bytes);
        }

        /// <summary>
        /// Проверить структуру сетевого сообщения перед записью.
        /// </summary>
        /// <param name="record">Запись, подготовленная сетевым процессом.</param>
        public void AddNetwork(string record)
        {
            if (NetworkTrace.IsRecord(record))
            {
                lock (recent)
                    Append(record);
            }
        }

        /// <summary>
        /// Начать сеанс и записать режим маршрутизации без имён сайтов и программ.
        /// </summary>
        /// <param name="profile">Выбранный профиль.</param>
        /// <param name="plan">Правила текущего подключения.</param>
        public void Begin(Profile profile, TrafficPlan plan)
        {
            Add(profile.Scheme == "https" ? EventId.StartHttps : EventId.StartHttp);
            var routing = Diagnostic.Routing(plan).Format(DateTime.UtcNow);
            lock (recent)
                Append(routing + " domains=" + plan.Domains.Count + " apps=" + plan.Applications.Count +
                    " port=" + profile.Port);
        }

        /// <summary>
        /// Записать событие без дополнительных полей.
        /// </summary>
        /// <param name="id">Код события.</param>
        public void Add(EventId id) => Add(new Diagnostic(id));

        /// <summary>
        /// Записать безопасную категорию ошибки.
        /// </summary>
        /// <param name="ex">Перехваченное исключение.</param>
        public void Error(Exception ex) => Add(Diagnostic.FromException(ex));

        /// <summary>
        /// Обновить счётчики проверок и записать событие сеанса.
        /// </summary>
        /// <param name="item">Диагностическое событие с числовыми параметрами.</param>
        public void Add(Diagnostic item)
        {
            if (!Enum.IsDefined(typeof(EventId), item.Id))
                return;
            lock (recent)
            {
                bool connecting = item.Id == EventId.StartHttp || item.Id == EventId.StartHttps ||
                    item.Id == EventId.StartManaged;
                if (connecting)
                {
                    session = NewSession();
                    passed = failed = 0;
                }

                var line = item.Format(DateTime.UtcNow);
                if (connecting || item.Id == EventId.AppStart)
                    line += " platform=windows os=" + Environment.OSVersion.Version +
                        " version=" + typeof(Journal).Assembly.GetName().Version.ToString(3) + " engine=1.14.10";

                if (item.NextMs >= 0)
                {
                    if (item.Id == EventId.ProbeOk)
                        passed++;
                    else if (item.Id != EventId.RoutesPending)
                        failed++;
                    line += string.Format(CultureInfo.InvariantCulture, " probesOk={0} probesFailed={1}", passed, failed);
                }
                Append(line);
            }
        }

        /// <summary>
        /// Привязать строку к сеансу и поставить её в очередь записи.
        /// </summary>
        /// <param name="record">Проверенная строка события.</param>
        /// <param name="localDetail">Только для окна, исключается из файла и экспорта.</param>
        void Append(string record, string localDetail = null)
        {
            if (disposed)
                return;
            string line = record + " session=" + session;
            if (recent.Count >= DisplayCount)
                recent.Dequeue();
            recent.Enqueue(localDetail == null ? line : line + " | " + localDetail);
            revision++;
            file.Append(line);
        }

        /// <summary>
        /// Показать названия группы и серверов локально без сохранения пользовательских подписей на диске.
        /// </summary>
        /// <param name="detail">Описание перехода и причины.</param>
        /// <param name="stopped">Признак остановки маршрута.</param>
        public void RouteChanged(string detail, bool stopped)
        {
            string eventName = stopped ? "WARNING event=GroupStopped" : "INFO event=GroupChanged";
            lock (recent)
                Append(DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss.fff'Z' ", CultureInfo.InvariantCulture) + eventName, detail);
        }

        /// <summary>
        /// Записать смену результата проверки без имени профиля, его ключа и внешнего IP.
        /// </summary>
        /// <param name="reading">Завершённое измерение.</param>
        /// <param name="isProxy">Признак HTTP-прокси, VPN или отсутствие профиля для прямого выхода.</param>
        /// <param name="localName">Имя подключения только для окна журнала.</param>
        public void ExitCheck(ExitReading reading, bool? isProxy, string localName)
        {
            string route = isProxy switch { true => "proxy", false => "vpn", null => "direct" };
            string record = reading.Available
                ? "INFO event=ExitCheckRestored route=" + route + " ms=" + reading.Milliseconds.ToString(CultureInfo.InvariantCulture)
                : "WARNING event=ExitCheckFailed route=" + route + " reason=" + reading.Failure;
            if (reading.StatusCode != 0)
                record += " code=" + reading.StatusCode.ToString(CultureInfo.InvariantCulture);
            lock (recent)
                Append(DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss.fff'Z' ", CultureInfo.InvariantCulture) + record, localName);
        }

        /// <summary>
        /// Собрать снимок последних событий для окна журнала.
        /// </summary>
        /// <returns>Записи в хронологическом порядке.</returns>
        public string[] Entries()
        {
            long cursor = 0;
            return Entries(ref cursor);
        }

        /// <summary>
        /// Получить новые строки из доступной истории без повторной выдачи прочитанных.
        /// </summary>
        /// <param name="cursor">Номер последней прочитанной записи. Для первого запроса передайте ноль.</param>
        /// <returns>Новые строки по порядку, максимум <see cref="DisplayCount"/> последних событий.</returns>
        public string[] Entries(ref long cursor)
        {
            lock (recent)
            {
                if (cursor == revision)
                    return Array.Empty<string>();

                int count = cursor >= 0 && cursor < revision
                    ? (int)Math.Min(recent.Count, revision - cursor)
                    : recent.Count;
                cursor = revision;
                return recent.Skip(recent.Count - count).ToArray();
            }
        }

        /// <summary>
        /// Сохранить обе части журнала в одном файле.
        /// </summary>
        /// <param name="destination">Выбранное имя файла.</param>
        /// <returns>Задача, возвращающая полный путь к экспорту.</returns>
        public Task<string> ExportAsync(string destination) => file.ExportAsync(destination);

        /// <summary>
        /// Завершить приём и фоновую запись событий.
        /// </summary>
        public void Dispose()
        {
            lock (recent)
                disposed = true;
            file.Dispose();
        }
    }
}
