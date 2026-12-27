// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace RelativeProxy
{
    /// <summary>
    /// Хранилище общедоступных выпусков. Не имеет доступа к маршрутам и профилям.
    /// </summary>
    internal sealed class CatalogStore
    {
        /// <summary>
        /// Каталог пользователя вне зашифрованных настроек и директории установки.
        /// </summary>
        public static readonly CatalogStore Local = new CatalogStore(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RelativeProxy", "catalog"));

        /// <summary>
        /// Корень файлов с проверенными именами.
        /// </summary>
        readonly string folder;

        /// <summary>
        /// Короткая блокировка для публикации снимка. Сеть работает вне неё.
        /// </summary>
        readonly object sync = new object();

        /// <summary>
        /// Смена указателя и параметров проверки одной заменой файла.
        /// </summary>
        volatile JObject state = new JObject();

        /// <summary>
        /// Индекс опубликованного выпуска.
        /// </summary>
        volatile CatalogDirectory directory;

        /// <summary>
        /// Запрет одновременных ручных и фоновых загрузок.
        /// </summary>
        volatile bool busy;

        /// <summary>
        /// Время следующего повтора при недоступном диске.
        /// </summary>
        long retry;

        /// <summary>
        /// Последнее сообщение, включая ошибки сохранения.
        /// </summary>
        public string Result { get; private set; }

        /// <summary>
        /// Автоматическая проверка включена по умолчанию.
        /// </summary>
        public bool Auto => (bool?)state["auto"] ?? true;

        /// <summary>
        /// Последняя успешная проверка в UTC.
        /// </summary>
        public long Success => (long?)state["success"] ?? 0;

        /// <summary>
        /// Наличие предыдущей версии поиска, включая стартовый снимок.
        /// </summary>
        public bool CanRollback => state["previous"] != null;

        /// <summary>
        /// Пользователь уже отклонил изменения назначений этого выпуска.
        /// </summary>
        public bool Dismissed => (string)state["dismissed"] == directory?.Release.Tag;

        /// <summary>
        /// Последнее сравнение по версии настроек и выпуска, чтобы не раскрывать наборы при каждом обновлении счётчика.
        /// </summary>
        volatile Tuple<string, string, string> reviewed;

        /// <summary>
        /// Проверяет необходимость решения только по загруженному индексу.
        /// </summary>
        /// <param name="data">Сохранённые назначения.</param>
        /// <returns>Предложение сравнить изменённые адреса или отсутствие изменений.</returns>
        public string Notice(ClientSettings data)
        {
            var snapshot = directory;
            if (data?.Catalog == null || snapshot == null || Dismissed)
                return null;
            var known = reviewed;
            if (known != null && known.Item1 == data.Revision && known.Item2 == snapshot.Release.Tag)
                return known.Item3;
            string message;
            try
            {
                message = snapshot.Propose(data).Notice;
            }
            catch (DisplayError)
            {
                message = "Проверьте ограничения выбранных наборов.";
            }
            reviewed = Tuple.Create(data.Revision, snapshot.Release.Tag, message);
            return message;
        }

        /// <summary>
        /// Фоновая операция уже выполняется.
        /// </summary>
        public bool Busy => busy;

        /// <summary>
        /// Открывает файлы только при первом запросе к индексу.
        /// </summary>
        /// <param name="path">Путь к изолированному каталогу данных.</param>
        public CatalogStore(string path) { folder = path; }

        /// <summary>
        /// Выбирает рабочий снимок при запуске. Настройки сеанса от него не зависят.
        /// </summary>
        public CatalogDirectory Directory
        {
            get
            {
                if (directory != null)
                    return directory;
                lock (sync)
                {
                    if (directory == null)
                        Load();
                    return directory;
                }
            }
        }

        /// <summary>
        /// Проверяет контрольную сумму также после перезапуска.
        /// </summary>
        /// <param name="key">Тег и сумма либо пустая строка для встроенного выпуска.</param>
        /// <returns>Проверенный индекс.</returns>
        CatalogDirectory Open(string key)
        {
            if (string.IsNullOrEmpty(key))
                return CatalogDirectory.Seed.Value;
            ClientSettings.Require(Regex.IsMatch(key, @"\A[0-9]{14}-[a-f0-9]{64}\z"));
            string path = Path.Combine(folder, key + ".yml");
            ClientSettings.Require(new FileInfo(path).Length <= V2FlyRelease.MaxBytes);
            return new CatalogDirectory(new V2FlyRelease(key.Substring(0, 14), File.ReadAllBytes(path), key.Substring(15)));
        }

        /// <summary>
        /// Повреждение загруженного файла не блокирует первый запуск без сети.
        /// </summary>
        void Load()
        {
            try
            {
                string path = Path.Combine(folder, "state.json");
                if (File.Exists(path))
                {
                    ClientSettings.Require(new FileInfo(path).Length <= 8192);
                    var saved = JObject.Parse(File.ReadAllText(path));
                    ClientSettings.Require((long?)saved["attempt"] >= 0 && ((long?)saved["success"] ?? 0) >= 0);
                    ClientSettings.Require(saved["auto"] == null || saved["auto"].Type == JTokenType.Boolean);
                    state = saved;
                }
                Result = (string)state["result"] ?? "Проверок пока не было";
                directory = Open((string)state["current"]);
            }
            catch (Exception)
            {
                var fallback = state["previous"]?.Type == JTokenType.String ? (string)state["previous"] : "";
                try
                { directory = Open(fallback); }
                catch (Exception) { fallback = ""; directory = CatalogDirectory.Seed.Value; }
                state["current"] = fallback ?? "";
                state.Remove("previous");
                state["attempt"] = 0;
                Result = "Кэш недоступен. Открыта резервная версия.";
            }
        }

        /// <summary>
        /// Записывает данные до публикации имени файла.
        /// </summary>
        /// <param name="name">Проверенное имя.</param>
        /// <param name="bytes">Данные для атомарной замены.</param>
        void Write(string name, byte[] bytes)
        {
            System.IO.Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, name);
            string temp = path + ".tmp";
            try
            {
                using (var output = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    output.Write(bytes, 0, bytes.Length);
                    output.Flush(true);
                }
                if (File.Exists(path))
                    File.Replace(temp, path, null);
                else
                    File.Move(temp, path);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        /// <summary>
        /// Публикует метаданные только после успешной записи.
        /// </summary>
        /// <param name="next">Состояние целиком.</param>
        void Commit(JObject next)
        {
            if (next["attempt"] == null)
                next["attempt"] = 0;
            Write("state.json", Encoding.UTF8.GetBytes(next.ToString(Formatting.None)));
            state = next;
            Result = (string)state["result"] ?? "Проверок пока не было";
        }

        /// <summary>
        /// Меняет настройку либо скрывает уведомление об отклонённом выпуске.
        /// </summary>
        /// <param name="auto">Новый режим при изменении.</param>
        /// <param name="dismiss">Тег рассмотренного предложения.</param>
        public void Configure(bool? auto = null, string dismiss = null)
        {
            lock (sync)
            {
                if (directory == null)
                    Load();
                var next = (JObject)state.DeepClone();
                if (auto.HasValue)
                    next["auto"] = auto.Value;
                if (dismiss != null)
                    next["dismissed"] = dismiss;
                Commit(next);
            }
        }

        /// <summary>
        /// Возвращает предыдущий индекс без изменения действующих назначений.
        /// </summary>
        public void Rollback()
        {
            lock (sync)
            {
                if (busy || !CanRollback)
                    throw new DisplayError("Откат сейчас недоступен.");
                var previous = Open((string)state["previous"]);
                var next = (JObject)state.DeepClone();
                next["rejected"] = Directory.Release.Tag;
                next["current"] = (string)state["previous"];
                next.Remove("previous");
                next["result"] = "Поиск возвращён к предыдущему выпуску.";
                Commit(next);
                directory = previous;
            }
        }

        /// <summary>
        /// Учитывает пропущенную проверку и уменьшает частоту повторов при ошибке.
        /// </summary>
        /// <param name="now">Время UTC в секундах.</param>
        /// <param name="manual">Запрос пользователя.</param>
        /// <returns>Можно начать новую проверку.</returns>
        bool Due(long now, bool manual)
        {
            long last = (long?)state["attempt"] ?? 0;
            long interval = manual ? 30 : last > Success ? 3600 : 86400;
            return !busy && (manual || Auto) && now >= retry && (last == 0 || last > now || now - last >= interval);
        }

        /// <summary>
        /// Загружает выпуск в фоне. Прежняя версия доступна до конца транзакции.
        /// </summary>
        /// <param name="now">Время UTC в секундах.</param>
        /// <param name="manual">Ручной запрос.</param>
        /// <param name="fetch">Локальная подмена только транспорта для тестов.</param>
        /// <returns>Выполнялась ли попытка.</returns>
        public bool Check(long now, bool manual, Func<string, int, byte[]> fetch = null)
        {
            CatalogDirectory current;
            lock (sync)
            {
                current = Directory;
                if (!Due(now, manual))
                    return false;
                busy = true;
            }
            try
            {
                string rejected = (string)state["rejected"];
                var result = fetch == null ? CatalogDownload.Check(current.Release.Tag, rejected) :
                    CatalogDownload.Read(current.Release.Tag, rejected, fetch);
                var index = result.Release == null ? null : new CatalogDirectory(result.Release);
                lock (sync)
                {
                    if (!manual && !Auto)
                        return false;
                    var next = (JObject)state.DeepClone();
                    next["attempt"] = next["success"] = now;
                    next["result"] = "Новых выпусков нет";
                    if (index != null)
                    {
                        string key = index.Release.Tag + "-" + V2FlyRelease.Digest(result.Bytes);
                        Write(key + ".yml", result.Bytes);
                        next["previous"] = (string)state["current"] ?? "";
                        next["current"] = key;
                        next["result"] = "Получен выпуск " + index.Release.Tag;
                    }
                    Commit(next);
                    if (index != null)
                        directory = index;
                    Cleanup();
                }
            }
            catch (Exception)
            {
                lock (sync)
                {
                    var next = (JObject)state.DeepClone();
                    next["attempt"] = now;
                    next["result"] = "Не удалось проверить выпуск. Сохранена рабочая версия.";
                    try
                    { Commit(next); }
                    catch (Exception) { retry = now + 3600; Result = "Не удалось записать каталог. Проверьте место на диске."; }
                }
            }
            finally { busy = false; }
            return true;
        }

        /// <summary>
        /// Удаляет только собственные старые файлы после фиксации двух доступных версий.
        /// </summary>
        void Cleanup()
        {
            try
            {
                foreach (string file in System.IO.Directory.EnumerateFiles(folder, "*.yml"))
                {
                    var key = Path.GetFileNameWithoutExtension(file);
                    if (Regex.IsMatch(key, @"\A[0-9]{14}-[a-f0-9]{64}\z") &&
                        key != (string)state["current"] && key != (string)state["previous"])
                        File.Delete(file);
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
