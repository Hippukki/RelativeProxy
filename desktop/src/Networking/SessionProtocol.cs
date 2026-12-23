// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.IO;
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
        public static bool TryReadSettings(Stream pipe, out Profile profile, out TrafficPlan plan)
        {
            profile = null;
            plan = null;
            using (var input = new BinaryReader(pipe, Encoding.UTF8, true))
            {
                int length = input.ReadInt32();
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
        public static int ReadStop(Stream pipe)
        {
            try
            {
                return pipe.ReadByte();
            }
            catch
            {
                // Потеря канала не означает согласие пользователя на снятие блокировки.
                return -1;
            }
        }
    }
}
