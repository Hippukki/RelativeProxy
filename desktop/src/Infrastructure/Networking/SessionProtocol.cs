// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.IO;
using System.Runtime.Serialization;
using System.Text;

namespace RelativeProxy
{
    /// <summary>
    /// Протокол двустороннего канала сетевого сеанса.
    /// </summary>
    internal static class SessionProtocol
    {
        /// <summary>
        /// Байт явного запроса на отключение.
        /// </summary>
        public const byte Stop = 0x44;

        /// <summary>
        /// Запросить сведения о регионах выбранных браузерных выходов.
        /// </summary>
        public const byte BrowserOn = 0x42;

        /// <summary>
        /// Прекратить определение регионов, сохранив сам туннель.
        /// </summary>
        public const byte BrowserOff = 0x43;

        /// <summary>
        /// Дневные значения не записались в хранилище текущего пользователя.
        /// </summary>
        public const byte StorageFailure = 0x45;

        /// <summary>
        /// Отрицательное значение отделяет версионированный снимок от длины старого профиля.
        /// </summary>
        const int Managed = -2;

        /// <summary>
        /// Отправить только назначения и реквизиты участвующих выходов, без ссылок подписок.
        /// </summary>
        /// <param name="pipe">Проверенный именованный канал.</param>
        /// <param name="settings">Применяемый снимок устройства.</param>
        /// <param name="budgets">Расход текущих периодов до запуска.</param>
        public static void WriteSettings(Stream pipe, ClientSettings settings, TrafficSeed[] budgets = null)
        {
            byte[] packet;
            try
            {
                packet = SettingsCodec.Write(new WorkerFrame
                {
                    Settings = SessionPlan.ForWorker(settings),
                    Budgets = budgets ?? Array.Empty<TrafficSeed>()
                });
            }
            catch (Exception error) when (error is InvalidDataException or SerializationException)
            {
                throw new DisplayError("Не удалось подготовить настройки подключения. Проверьте подключения и маршруты.",
                    EventId.WorkerSettingsInvalid);
            }

            try
            {
                using (var writer = new BinaryWriter(pipe, Encoding.UTF8, true))
                {
                    writer.Write(Managed);
                    writer.Write(packet.Length);
                    writer.Write(packet);
                    writer.Flush();
                }
            }
            finally { Array.Clear(packet, 0, packet.Length); }
        }

        /// <summary>
        /// Отправить профиль и маршруты в сетевой процесс.
        /// </summary>
        /// <param name="pipe">Канал связи с сетевым процессом.</param>
        /// <param name="profile">Профиль прокси.</param>
        /// <param name="plan">Правила маршрутизации.</param>
        public static void WriteSettings(Stream pipe, Profile profile, TrafficPlan plan)
        {
            var packet = profile.Encode();
            try
            {
                using (var writer = new BinaryWriter(pipe, Encoding.UTF8, true))
                {
                    writer.Write(packet.Length);
                    writer.Write(packet);
                    byte[] routes = plan.Encode();
                    writer.Write(routes.Length);
                    writer.Write(routes);
                    writer.Flush();
                }
            }
            finally { Array.Clear(packet, 0, packet.Length); }
        }

        /// <summary>
        /// Прочитать и проверить параметры сеанса.
        /// </summary>
        /// <param name="pipe">Канал главного окна.</param>
        /// <param name="profile">Восстановленный профиль.</param>
        /// <param name="plan">Восстановленный план.</param>
        /// <returns>Истина после чтения обоих блоков целиком.</returns>
        public static bool TryReadSettings(Stream pipe, out Profile profile, out TrafficPlan plan) =>
            TryReadSettings(pipe, out profile, out plan, out var settings, out _) && settings == null;

        /// <summary>
        /// Выбрать формат канала по первому слову и проверить все данные в сетевом процессе.
        /// </summary>
        /// <param name="pipe">Канал главного окна.</param>
        /// <param name="profile">Прежний профиль или отсутствие значения в новом формате.</param>
        /// <param name="plan">Прежний план маршрутов.</param>
        /// <param name="settings">Версионированные настройки нескольких выходов.</param>
        /// <param name="budgets">Значения накопленного расхода при старте.</param>
        /// <returns>Истина после чтения пакета целиком.</returns>
        public static bool TryReadSettings(Stream pipe, out Profile profile, out TrafficPlan plan, out ClientSettings settings,
            out TrafficSeed[] budgets)
        {
            budgets = Array.Empty<TrafficSeed>();
            profile = null;
            plan = null;
            settings = null;
            using (var input = new BinaryReader(pipe, Encoding.UTF8, true))
            {
                int length = input.ReadInt32();
                if (length == Managed)
                {
                    int size = input.ReadInt32();
                    if (size <= 0 || size > SettingsCodec.MaxBytes)
                        return false;
                    byte[] packet = input.ReadBytes(size);
                    try
                    {
                        if (packet.Length != size)
                            return false;
                        var frame = SettingsCodec.Read<WorkerFrame>(packet);
                        if (frame?.Settings == null || frame.Budgets == null || frame.Budgets.Length > ClientSettings.MaxConnections)
                            return false;
                        settings = frame.Settings;
                        budgets = frame.Budgets;
                        settings.Validate();
                        return true;
                    }
                    finally { Array.Clear(packet, 0, packet.Length); }
                }
                if (length < 1 || length > 6000)
                    return false;
                byte[] data = input.ReadBytes(length);
                try
                {
                    if (data.Length != length)
                        return false;
                    profile = Profile.Decode(data);
                }
                finally { Array.Clear(data, 0, data.Length); }
                int rulesLength = input.ReadInt32();
                if (rulesLength < 6 || rulesLength > TrafficPlan.MaxBytes)
                    return false;
                var routes = input.ReadBytes(rulesLength);
                if (routes.Length != rulesLength)
                    return false;
                plan = TrafficPlan.Decode(routes);
            }
            return true;
        }

        /// <summary>
        /// Передавать сообщения обработчику до закрытия канала.
        /// </summary>
        /// <param name="pipe">Канал связи с сетевым процессом.</param>
        /// <param name="report">Обработчик кода и данных сообщения.</param>
        public static void ReadReports(Stream pipe, Action<string, string> report)
        {
            bool ended = false;
            using (var reader = new StreamReader(pipe, new UTF8Encoding(false), false, 2048, true))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    int separator = line.IndexOf('|');
                    if (separator < 0)
                        continue;
                    string kind = line.Substring(0, separator);
                    report(kind, line.Substring(separator + 1));
                    if (SessionStatus.IsTerminal(kind))
                        ended = true;
                }
            }
            if (!ended)
                throw new IOException("Worker stopped");
        }

        /// <summary>
        /// Дождаться команды отключения.
        /// </summary>
        /// <param name="pipe">Канал связи с сетевым процессом.</param>
        /// <returns>Прочитанный байт или −1 при потере канала.</returns>
        /// <param name="browser">Обработчик подписки на безопасные сведения о регионе.</param>
        /// <param name="failure">Отзыв разрешения на работу ограниченных выходов после ошибки записи.</param>
        public static int ReadStop(Stream pipe, Action<bool> browser = null, Action failure = null)
        {
            try
            {
                while (true)
                {
                    int command = pipe.ReadByte();
                    if (command == StorageFailure)
                    {
                        failure?.Invoke();
                        continue;
                    }
                    if (command != BrowserOn && command != BrowserOff)
                        return command;
                    browser?.Invoke(command == BrowserOn);
                }
            }
            catch
            {
                // Потеря канала не означает согласие пользователя на снятие блокировки.
                return -1;
            }
        }
    }
}
