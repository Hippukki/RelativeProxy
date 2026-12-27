// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System.Collections.Generic;
using System.IO;
using System.Text;

namespace RelativeProxy
{
    /// <summary>
    /// Кодек общего формата маршрутов для реестра и канала сеанса.
    /// </summary>
    internal static class TrafficPlanCodec
    {
        /// <summary>
        /// Номер версии формата.
        /// </summary>
        const byte Version = 1;

        /// <summary>
        /// Бит выбора прокси.
        /// </summary>
        const byte ProxyFlag = 1;

        /// <summary>
        /// Бит правила приложения.
        /// </summary>
        const byte ApplicationFlag = 2;

        /// <summary>
        /// Записать план в бинарном формате.
        /// </summary>
        /// <param name="plan">Правила маршрутизации.</param>
        /// <returns>Байты плана в порядке редактора.</returns>
        public static byte[] Encode(TrafficPlan plan)
        {
            using (var buffer = new MemoryStream())
            using (var writer = new BinaryWriter(buffer, Encoding.UTF8))
            {
                writer.Write(Version);
                writer.Write((byte)(plan.DefaultProxy ? 1 : 0));
                writer.Write(plan.Items.Count);
                foreach (var entry in plan.Items)
                {
                    writer.Write((byte)((entry.App ? ApplicationFlag : 0) | (entry.Proxy ? ProxyFlag : 0)));
                    writer.Write(entry.Name);
                }
                if (buffer.Length > TrafficPlan.MaxBytes)
                    throw new DisplayError("Слишком длинные списки. Сократите имена программ или число правил.");
                return buffer.ToArray();
            }
        }

        /// <summary>
        /// Прочитать правила и проверить их формат.
        /// </summary>
        /// <param name="data">Байты сохранённого плана.</param>
        /// <returns>Проверенный план маршрутизации.</returns>
        /// <exception cref="System.IO.InvalidDataException">Нарушена структура бинарной записи.</exception>
        public static TrafficPlan Decode(byte[] data)
        {
            if (data == null || data.Length > TrafficPlan.MaxBytes)
                throw new InvalidDataException();
            using (var buffer = new MemoryStream(data, false))
            using (var reader = new BinaryReader(buffer, new UTF8Encoding(false, true)))
            {
                if (reader.ReadByte() != Version)
                    throw new InvalidDataException();
                int mode = reader.ReadByte(), count = reader.ReadInt32();
                if (mode > 1 || count < 0 || count > TrafficPlan.Limit)
                    throw new InvalidDataException();
                var entries = new List<RouteEntry>();
                for (int i = 0; i < count; i++)
                {
                    int flags = reader.ReadByte();
                    if (flags > (ApplicationFlag | ProxyFlag))
                        throw new InvalidDataException();
                    var raw = reader.ReadString();
                    var item = new RouteEntry((flags & ApplicationFlag) != 0, (flags & ProxyFlag) != 0, raw);
                    if (raw != item.Name)
                        throw new InvalidDataException();
                    entries.Add(item);
                }
                if (buffer.Position != buffer.Length)
                    throw new InvalidDataException();
                return new TrafficPlan(mode == 1, entries);
            }
        }
    }
}
