// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace RelativeProxy
{
    /// <summary>
    /// Хранилище дневных срезов процесса пользователя. Отдельно от настроек профилей и пакетов QR.
    /// </summary>
    internal sealed class TrafficArchive
    {
        /// <summary>
        /// Загрузчик защищённой записи дня.
        /// </summary>
        readonly Func<int, byte[]> read;

        /// <summary>
        /// Атомарное сохранение данных одного дня.
        /// </summary>
        readonly Action<int, byte[]> write;

        /// <summary>
        /// Опубликованные дни больше не меняются. Чтение снимка не ждёт записи или шифрования.
        /// </summary>
        readonly ConcurrentDictionary<int, TrafficDay> days = new();

        /// <summary>
        /// Незавершённые дни. Значение содержит приращение до чтения прежней истории,
        /// а null означает, что сумма уже в кеше и осталось только записать файл.
        /// </summary>
        readonly Dictionary<int, TrafficDay> pending = new();

        /// <summary>
        /// Только писатели обязаны соблюдать порядок замены файлов и повторных попыток.
        /// </summary>
        readonly object writer = new();

        /// <summary>
        /// Номер изменения в памяти для обновления графиков только при поступлении данных.
        /// </summary>
        private long revision;

        /// <summary>
        /// Последний полученный пакет статистики, включая ещё не записанные данные.
        /// </summary>
        public long Revision => System.Threading.Interlocked.Read(ref revision);

        /// <summary>
        /// Инициализировать архив без обращения к диску до первого запроса.
        /// </summary>
        /// <param name="read">Чтение защищённого дневного файла.</param>
        /// <param name="write">Атомарная замена дневной записи.</param>
        public TrafficArchive(Func<int, byte[]> read, Action<int, byte[]> write)
        {
            this.read = read;
            this.write = write;
        }

        /// <summary>
        /// Восстановить защищённые данные. Ошибка чтения не заменяется нулевым значением.
        /// </summary>
        /// <param name="day">Проверенный ключ местного дня.</param>
        /// <returns>Загруженное состояние либо новый день.</returns>
        TrafficDay Load(int day)
        {
            var bytes = read(day);
            try
            {
                var data = bytes == null ? new TrafficDay { Day = day } : SettingsCodec.Read<TrafficDay>(bytes);
                data.Validate();
                ClientSettings.Require(data.Day == day);
                return data;
            }
            finally
            {
                if (bytes != null)
                    Array.Clear(bytes, 0, bytes.Length);
            }
        }

        /// <summary>
        /// Открыть день с ленивым чтением. Ошибка загрузки не попадает в кеш.
        /// </summary>
        /// <param name="day">Ключ местного дня.</param>
        /// <returns>Снимок только для чтения.</returns>
        TrafficDay Get(int day) => days.GetOrAdd(day, Load);

        /// <summary>
        /// Скопировать счётчики для следующего обновления или внешнего отчёта.
        /// </summary>
        /// <param name="source">Срез одного дня.</param>
        /// <returns>Независимые строки и отметки.</returns>
        static TrafficDay Copy(TrafficDay source) => new()
        {
            Day = source.Day,
            Rows = source.Rows.Select(row => row.Copy()).ToList(),
            Alerts = source.Alerts.ToList()
        };

        /// <summary>
        /// Принять приращение один раз. После отказа хранилища повторять только Flush.
        /// </summary>
        /// <param name="packet">Порция дневных приращений и отметок.</param>
        public void Add(TrafficDay packet)
        {
            packet.Validate();
            lock (writer)
            {
                if (pending.TryGetValue(packet.Day, out var previous) && previous != null)
                    previous.Merge(packet);
                else
                    pending[packet.Day] = Copy(packet);
                SavePending();
            }
        }

        /// <summary>
        /// Дождаться предыдущей записи и повторить неудавшиеся без повторного прибавления значений.
        /// </summary>
        public void Flush()
        {
            lock (writer)
                SavePending();
        }

        /// <summary>
        /// Сохранить каждый день независимо. Повреждение вчерашнего файла не мешает записать сегодняшний.
        /// </summary>
        void SavePending()
        {
            Exception failure = null;
            foreach (var (day, delta) in pending.ToArray())
            {
                try
                {
                    if (delta != null)
                    {
                        var next = Copy(Get(day));
                        next.Merge(delta);
                        next.Validate();
                        days[day] = next;
                        pending[day] = null;
                        System.Threading.Interlocked.Increment(ref revision);
                    }
                    SaveDay(days[day]);
                    pending.Remove(day);
                }
                catch (Exception error) { failure ??= error; }
            }
            if (failure != null)
                throw new IOException("Не удалось сохранить расход.", failure);
        }

        /// <summary>
        /// Записать снимок и очистить буфер независимо от результата замены.
        /// </summary>
        /// <param name="day">День из неизменяемого кеша.</param>
        void SaveDay(TrafficDay day)
        {
            var bytes = SettingsCodec.Write(day);
            try
            { write(day.Day, bytes); }
            finally { Array.Clear(bytes); }
        }

        /// <summary>
        /// Получить снимок без изменяемых ссылок на рабочие счётчики.
        /// </summary>
        /// <param name="start">Первый включённый день.</param>
        /// <param name="end">Последний включённый день.</param>
        /// <returns>Копии дневных срезов заданного интервала.</returns>
        public TrafficDay[] Read(DateTime start, DateTime end)
        {
            var result = new List<TrafficDay>();
            for (var date = start.Date; date <= end.Date; date = date.AddDays(1))
                result.Add(Copy(Get(TrafficDates.Key(date))));
            return result.ToArray();
        }

        /// <summary>
        /// Перед открытием ограниченного профиля проверить возможность сохранить текущий день.
        /// Обычный просмотр статистики никогда не пишет в архив.
        /// </summary>
        /// <param name="limits">Настройки расхода на момент запуска.</param>
        /// <param name="today">Местная дата начала сеанса.</param>
        /// <returns>Состояние пакетов с отметкой об ошибке чтения или записи.</returns>
        public TrafficSeed[] Prepare(IReadOnlyCollection<TrafficLimit> limits, DateTime today)
        {
            bool failed = false;
            try
            {
                lock (writer)
                {
                    // Присоединить задержанные приращения до расчёта лимитов. Сама проверка записи
                    // не добавляет расход и не оставляет пустую порцию в очереди при отказе чтения.
                    SavePending();
                    if (limits.Any(limit => limit.Stop))
                        SaveDay(Get(TrafficDates.Key(today)));
                }
            }
            catch (Exception) { failed = true; }
            var seeds = Seed(limits, today);
            if (failed)
                foreach (var seed in seeds)
                    seed.Unavailable = true;
            return seeds;
        }

        /// <summary>
        /// Рассчитать исходный расход каждого профиля за его собственный расчётный период.
        /// </summary>
        /// <param name="limits">Ограничения подключения на устройстве.</param>
        /// <param name="today">Текущая дата в часовом поясе устройства.</param>
        /// <param name="overview">Пустая сводка для показа расхода за ту же дату. При запуске ядра не нужна.</param>
        /// <returns>Начальные счётчики и состояние предупреждений по профилям.</returns>
        public TrafficSeed[] Seed(IEnumerable<TrafficLimit> limits, DateTime today, TrafficOverview overview = null)
        {
            var seeds = limits.Select(limit => new TrafficSeed
            {
                Profile = limit.Profile,
                Period = TrafficDates.Key(TrafficDates.Period(today, limit.Day))
            }).ToArray();
            if (seeds.Length == 0 && overview == null)
                return seeds;
            var map = seeds.ToDictionary(seed => seed.Profile);
            var markers = seeds.ToDictionary(seed => seed.Mark);
            var start = seeds.Length == 0 ? today.Date : TrafficDates.Date(seeds.Min(seed => seed.Period));
            for (var date = start; date <= today.Date; date = date.AddDays(1))
            {
                int key = TrafficDates.Key(date);
                try
                {
                    var day = Get(key);
                    foreach (var row in day.Rows)
                    {
                        bool included = map.TryGetValue(row.Profile, out var seed) && key >= seed.Period;
                        if (included)
                        {
                            seed.Recorded = true;
                            seed.Used = checked(seed.Used + row.Total);
                        }
                        overview?.Add(date, row, included ? seed : null);
                    }
                    foreach (string mark in day.Alerts)
                        if (markers.TryGetValue(mark, out var seed))
                            seed.Warned = true;
                }
                catch (Exception)
                {
                    if (overview != null)
                        overview.Unavailable = true;
                    foreach (var seed in seeds.Where(seed => key >= seed.Period))
                        seed.Unavailable = true;
                }
            }
            return seeds;
        }

        /// <summary>
        /// Проверить, какие профили нельзя открывать при следующем запуске или при ручной проверке.
        /// </summary>
        /// <param name="settings">Проверенный снимок настроек.</param>
        /// <param name="unavailable">При необходимости получить отдельно отказы чтения истории.</param>
        /// <returns>Идентификаторы выходов с запретом новых передач.</returns>
        public HashSet<string> Closed(ClientSettings settings, ISet<string> unavailable = null)
        {
            var limits = settings.Limits.Where(limit => limit.Stop).ToDictionary(limit => limit.Profile);
            var closed = new HashSet<string>();
            foreach (var seed in Seed(limits.Values, DateTime.Today))
            {
                if (seed.Unavailable)
                    unavailable?.Add(seed.Profile);
                if (seed.Unavailable || seed.Used >= limits[seed.Profile].Bytes)
                    closed.Add(seed.Profile);
            }
            return closed;
        }
    }
}
