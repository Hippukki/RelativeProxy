// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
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
        /// Кеш прочитанных дней для повторных запросов экрана и расчётных периодов.
        /// </summary>
        readonly Dictionary<int, TrafficDay> days = new Dictionary<int, TrafficDay>();

        /// <summary>
        /// Дни, для которых временно недоступна запись на диск.
        /// </summary>
        readonly HashSet<int> dirty = new HashSet<int>();

        /// <summary>
        /// Согласовать чтение из окна с записью в обработчике канала.
        /// </summary>
        readonly object sync = new object();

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
        TrafficDay Get(int day)
        {
            if (days.TryGetValue(day, out var loaded))
                return loaded;
            var bytes = read(day);
            try
            {
                var data = bytes == null ? new TrafficDay { Day = day } : SettingsCodec.Read<TrafficDay>(bytes);
                data.Validate();
                ClientSettings.Require(data.Day == day);
                days.Add(day, data);
                return data;
            }
            finally
            {
                if (bytes != null)
                    Array.Clear(bytes, 0, bytes.Length);
            }
        }

        /// <summary>
        /// Объединить новые байты и метки предупреждений, сохранив день до уведомления клиента.
        /// </summary>
        /// <param name="packet">Порция дневных приращений и отметок.</param>
        public void Add(TrafficDay packet)
        {
            lock (sync)
            {
                var stored = Get(packet.Day);
                stored.Merge(packet);
                System.Threading.Interlocked.Increment(ref revision);
                dirty.Add(packet.Day);
                Flush();
            }
        }

        /// <summary>
        /// Повторить неудавшиеся записи без повторного прибавления значений.
        /// </summary>
        public void Flush()
        {
            lock (sync)
                foreach (int day in dirty.ToArray())
                {
                    var bytes = SettingsCodec.Write(days[day]);
                    try
                    {
                        write(day, bytes);
                        dirty.Remove(day);
                    }
                    finally { Array.Clear(bytes, 0, bytes.Length); }
                }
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
            lock (sync)
                for (var date = start.Date; date <= end.Date; date = date.AddDays(1))
                {
                    var source = Get(TrafficDates.Key(date));
                    result.Add(new TrafficDay
                    {
                        Day = source.Day,
                        Rows = source.Rows.Select(row => row.Copy()).ToList(),
                        Alerts = source.Alerts.ToList()
                    });
                }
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
            var seeds = Seed(limits, today);
            if (!limits.Any(limit => limit.Stop))
                return seeds;
            try
            { Add(new TrafficDay { Day = TrafficDates.Key(today) }); }
            catch (Exception)
            {
                foreach (var seed in seeds)
                    seed.Unavailable = true;
            }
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
            lock (sync)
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
        /// <returns>Идентификаторы выходов с запретом новых передач.</returns>
        public HashSet<string> Closed(ClientSettings settings)
        {
            var limits = settings.Limits.Where(limit => limit.Stop).ToDictionary(limit => limit.Profile);
            return new HashSet<string>(Seed(limits.Values, DateTime.Today)
                .Where(seed => seed.Unavailable || seed.Used >= limits[seed.Profile].Bytes).Select(seed => seed.Profile));
        }
    }
}
