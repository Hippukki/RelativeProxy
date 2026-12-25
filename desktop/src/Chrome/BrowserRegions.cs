// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace RelativeProxy
{
    /// <summary>
    /// Координатор регионов, выполняющийся в сетевом процессе после подтверждения браузерной связи.
    /// </summary>
    internal sealed class BrowserRegions : IDisposable
    {
        /// <summary>
        /// Только назначения, применимые к браузеру на этом компьютере.
        /// </summary>
        readonly BrowserProjection projection;

        /// <summary>
        /// Проверка интереса подключённого расширения в процессе интерфейса.
        /// </summary>
        readonly Func<int> interest;

        /// <summary>
        /// Последний обработанный номер связи для отзыва ответов при быстром переподключении.
        /// </summary>
        int generation;

        /// <summary>
        /// Отправка запроса через выбранный выход.
        /// </summary>
        readonly Func<string, CancellationToken, Task<byte[]>> fetch;

        /// <summary>
        /// Запросы с подтверждёнными адресами для защиты от запоздалых ответов.
        /// </summary>
        readonly Dictionary<string, BrowserLookup> lookups = new Dictionary<string, BrowserLookup>();

        /// <summary>
        /// Подтверждённые результаты по ключам профилей.
        /// </summary>
        readonly Dictionary<string, RegionData> regions = new Dictionary<string, RegionData>();

        /// <summary>
        /// Время очередной пробы в секундах Unix.
        /// </summary>
        readonly Dictionary<string, long> expires = new Dictionary<string, long>();

        /// <summary>
        /// Действующие браузерные выходы. Прямые и заблокированные подключения сюда не попадают.
        /// </summary>
        HashSet<string> required;

        /// <summary>
        /// Последний отправленный пакет без локальных идентификаторов и данных входа.
        /// </summary>
        string published;

        /// <summary>
        /// Подготовить независимый кеш результатов на время одной сессии.
        /// </summary>
        /// <param name="plan">Проверенный план сеанса.</param>
        /// <param name="interest">Номер активной связи или ноль после её закрытия.</param>
        /// <param name="fetch">Транспорт проверки через конкретный профиль.</param>
        public BrowserRegions(SessionPlan plan, Func<int> interest, Func<string, CancellationToken, Task<byte[]>> fetch)
        {
            projection = new BrowserProjection(plan);
            this.interest = interest;
            this.fetch = fetch;
        }

        /// <summary>
        /// Обесценить результат при смене выхода или истечении времени подтверждения.
        /// </summary>
        /// <param name="id">Идентификатор проверяемого выхода.</param>
        /// <param name="readings">Свежие измерения контроллера.</param>
        /// <param name="now">Момент проверки в секундах Unix.</param>
        /// <returns>Истина, если прежний ответ уже нельзя показывать.</returns>
        bool Stale(string id, IReadOnlyDictionary<string, ExitReading> readings, long now)
        {
            if (!required.Contains(id) || !readings.TryGetValue(id, out var current) || !current.Available)
                return true;
            var expected = lookups[id].Expected;
            return expected.Address != current.Exit?.Address || expected.Country != current.Exit?.Country ||
                expires.TryGetValue(id, out var until) && (now >= until || until > now + 900);
        }

        /// <summary>
        /// Ограничить число одновременных запросов без задержки других групп.
        /// </summary>
        /// <param name="readings">Показания фактических выходов.</param>
        void StartMissing(IReadOnlyDictionary<string, ExitReading> readings)
        {
            int free = 4 - lookups.Values.Count(lookup => !lookup.Request.IsCompleted);
            foreach (var id in required)
            {
                if (free <= 0)
                    break;
                if (lookups.ContainsKey(id) || !readings.TryGetValue(id, out var reading) ||
                    !reading.Available || reading.Exit == null)
                    continue;
                lookups.Add(id, new BrowserLookup(id, reading.Exit, fetch));
                free--;
            }
        }

        /// <summary>
        /// Отозвать прежние координаты до получения нового ответа и опубликовать только изменённый пакет.
        /// </summary>
        /// <param name="changed">Изменились измерения или назначения.</param>
        /// <param name="now">Момент проверки в секундах Unix.</param>
        /// <param name="selected">Выходы, подтверждённые ядром.</param>
        /// <param name="readings">Проверки доступности каждого выхода.</param>
        /// <returns>Код состояния и безопасное представление либо отсутствие изменений.</returns>
        public string Update(bool changed, long now, IReadOnlyDictionary<string, string> selected,
            IReadOnlyDictionary<string, ExitReading> readings)
        {
            int connection = interest();
            if (connection != generation)
            {
                Reset();
                generation = connection;
            }
            if (connection == 0)
                return null;
            if (changed || required == null)
                required = projection.Outputs(selected);

            foreach (var id in lookups.Keys.Where(key => Stale(key, readings, now)).ToArray())
            {
                lookups[id].Dispose();
                lookups.Remove(id);
                regions.Remove(id);
                expires.Remove(id);
                changed = true;
            }
            StartMissing(readings);
            foreach (var entry in lookups)
            {
                if (!entry.Value.Request.IsCompleted || regions.ContainsKey(entry.Key))
                    continue;
                var result = entry.Value.Request.GetAwaiter().GetResult();
                regions.Add(entry.Key, result);
                expires.Add(entry.Key, now + (result.Ready ? 900 : 25));
                changed = true;
            }
            if (!changed && published != null)
                return null;
            var packet = projection.Packet(selected, readings, regions);
            if (packet == published)
                return null;
            published = packet;
            var state = regions.Values.Any(region => region.Ready) ? "ready" :
                required.Count == 0 ? "local" : regions.Count < required.Count ? "pending" : "unavailable";
            return state + "|" + packet;
        }

        /// <summary>
        /// Отменить все запросы при отключении связи с расширением.
        /// </summary>
        void Reset()
        {
            foreach (var lookup in lookups.Values)
                lookup.Dispose();
            lookups.Clear();
            regions.Clear();
            expires.Clear();
            required = null;
            published = null;
        }

        /// <summary>
        /// Отозвать результаты и освободить незавершённые проверки.
        /// </summary>
        public void Dispose() => Reset();
    }
}
