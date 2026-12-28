// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Linq;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace RelativeProxy
{
    /// <remarks>Передача отчётов и упорядоченная запись расхода без ожидания диска в потоке владельца.</remarks>
    internal sealed partial class ConnectionService
    {
        /// <summary>
        /// Ошибка хранилища действует до следующей проверки перед подключением.
        /// </summary>
        volatile bool trafficUnavailable;

        /// <summary>
        /// Нельзя полагаться на полноту текущих показаний.
        /// </summary>
        public bool ArchiveFailed => trafficUnavailable;

        /// <summary>
        /// Уведомление о достигнутом пороге после успешной записи.
        /// </summary>
        public event Action<string> UsageWarning;

        /// <summary>
        /// Принять сообщения вплоть до закрытия канала, включая последние приращения при остановке.
        /// </summary>
        /// <param name="current">Канал именно этого запуска.</param>
        /// <param name="settings">Настройки для восстановления расчётных периодов.</param>
        /// <returns>Завершение обработки отчётов и записи всех принятых пакетов.</returns>
        async Task RunWorker(ISessionWorker current, ClientSettings settings)
        {
            var changes = Channel.CreateUnbounded<Action>(new UnboundedChannelOptions { SingleReader = true });
            var process = Task.Run(async () =>
            {
                var usage = Channel.CreateBounded<string>(16);
                var saving = SaveTraffic(current, usage.Reader, changes.Writer);
                try
                {
                    var initial = Archive.Prepare(settings.Limits, DateTime.Today);
                    trafficUnavailable = initial.Any(seed => seed.Unavailable);
                    if (trafficUnavailable)
                        journal.Add(EventId.TrafficUnavailable);
                    if (Disconnecting)
                    {
                        changes.Writer.TryWrite(() => Report("STOPPED", "Подключение отменено."));
                        return;
                    }
                    current.Run(settings, initial, (code, message) =>
                    {
                        if (code == "NET")
                            journal.AddNetwork(message);
                        else if (code == "USAGE")
                        {
                            // Если диск надолго отстал, ждёт только фоновый читатель канала.
                            // Пропускать или перезаписывать порции расхода нельзя.
                            if (!usage.Writer.TryWrite(message))
                                usage.Writer.WriteAsync(message).AsTask().GetAwaiter().GetResult();
                        }
                        else
                            changes.Writer.TryWrite(() => Report(code, message));
                    });
                }
                finally
                {
                    usage.Writer.Complete();
                    try
                    { await saving.ConfigureAwait(false); }
                    finally { changes.Writer.Complete(); }
                }
            });
            await foreach (var apply in changes.Reader.ReadAllAsync())
            {
                try
                { apply(); }
                catch (Exception error) { journal.Error(error); }
            }
            await process;
        }

        /// <summary>
        /// Применять пакеты последовательно. При отказе остановить платные выходы и продолжить приём.
        /// </summary>
        /// <param name="current">Канал для сообщения об отказе учёта.</param>
        /// <param name="packets">Очередь приращений без потерь.</param>
        /// <param name="changes">Уведомления для контекста владельца.</param>
        /// <returns>Запись вплоть до последнего пакета.</returns>
        async Task SaveTraffic(ISessionWorker current, ChannelReader<string> packets, ChannelWriter<Action> changes)
        {
            await foreach (var packet in packets.ReadAllAsync().ConfigureAwait(false))
            {
                try
                {
                    var day = SettingsCodec.Read<TrafficDay>(Convert.FromBase64String(packet));
                    Archive.Add(day);
                    foreach (var mark in day.Alerts)
                    {
                        var id = mark.Split('/')[0];
                        changes.TryWrite(() => WarnTraffic(id));
                    }
                }
                catch (Exception)
                {
                    ReportArchiveFailure();
                    try
                    { current.StopMetered(); }
                    catch (Exception error) { journal.Error(error); }
                }
            }
        }

        /// <summary>
        /// Отметить недоступность архива один раз за сеанс.
        /// </summary>
        void ReportArchiveFailure()
        {
            if (!trafficUnavailable)
                journal.Add(EventId.TrafficUnavailable);
            trafficUnavailable = true;
        }

        /// <summary>
        /// Использовать название и порог из снимка, которому принадлежит пакет.
        /// </summary>
        /// <param name="id">Ключ ограниченного профиля.</param>
        void WarnTraffic(string id)
        {
            var profile = Active.FindProfile(id);
            var limit = Active.Settings.Limits.Find(policy => policy.Profile == id);
            if (profile == null || limit == null)
                return;
            journal.Add(EventId.TrafficWarning);
            UsageWarning?.Invoke("«" + profile.Name + "» · израсходовано не менее " + limit.Warn + "% пакета.");
        }
    }
}
