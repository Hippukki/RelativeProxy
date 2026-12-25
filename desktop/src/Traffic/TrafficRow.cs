// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Runtime.Serialization;

namespace RelativeProxy
{
    /// <summary>
    /// Один непересекающийся срез расхода за день. Адреса сайтов и пути программ в него не входят.
    /// </summary>
    [DataContract]
    internal sealed class TrafficRow
    {
        /// <summary>
        /// Фактическое направление на момент передачи.
        /// </summary>
        [DataMember(IsRequired = true)]
        public string Direction { get; set; }

        /// <summary>
        /// Идентификатор выхода либо метка обычной сети.
        /// </summary>
        [DataMember(IsRequired = true)]
        public string Profile { get; set; }

        /// <summary>
        /// Ключ фактической группы или служебной категории.
        /// </summary>
        [DataMember(IsRequired = true)]
        public string Group { get; set; }

        /// <summary>
        /// Подпись группы на момент передачи, в том числе для удалённых назначений.
        /// </summary>
        [DataMember]
        public string Label { get; set; }

        /// <summary>
        /// Набор каталога при однозначном совпадении.
        /// </summary>
        [DataMember]
        public string Service { get; set; }

        /// <summary>
        /// Имя программы без каталога или отсутствие данных о процессе.
        /// </summary>
        [DataMember]
        public string App { get; set; }

        /// <summary>
        /// Отправленные байты без повторного сложения итогов ядра.
        /// </summary>
        [DataMember]
        public long Up { get; set; }

        /// <summary>
        /// Байты ответа, полученные на этом выходе.
        /// </summary>
        [DataMember]
        public long Down { get; set; }

        /// <summary>
        /// Полный объём, списываемый локальным счётчиком.
        /// </summary>
        public long Total => checked(Up + Down);

        /// <summary>
        /// Уникальное сочетание признаков дневной строки.
        /// </summary>
        public string Key => string.Join("\0", Direction, Profile, Group, Label, Service, App);

        /// <summary>
        /// Добавить проверенные приращения без переполнения.
        /// </summary>
        /// <param name="up">Прирост отправленного объёма в байтах.</param>
        /// <param name="down">Прирост полученного объёма в байтах.</param>
        public void Add(long up, long down)
        {
            ClientSettings.Require(up >= 0 && down >= 0);
            Up = checked(Up + up);
            Down = checked(Down + down);
        }

        /// <summary>
        /// Вывести классификацию из фактической цепочки, учитывая общий адрес нескольких сервисов только один раз.
        /// </summary>
        /// <param name="plan">Состав активного сеанса.</param>
        /// <param name="flow">Соединение с подтверждённым направлением передачи.</param>
        /// <returns>Срез для однократного учёта этого потока.</returns>
        public static TrafficRow Classify(SessionPlan plan, TrafficFlow flow)
        {
            var profile = flow.Exit;
            bool direct = profile == ExitRoute.Direct;
            var direction = direct ? "direct" : plan.Servers[profile].IsProxy ? "proxy" : "vpn";
            var groupId = flow.Service ? "internal" : flow.Group ?? "unknown";
            var label = flow.Service ? "Служебный трафик" : "Не распознано";
            string service = null;
            if (!flow.Service && plan.Groups.TryGetValue(groupId, out var group))
            {
                label = group.Name;
                if (groupId == ExitRoute.Default && flow.Domain == null && flow.Application == null)
                {
                    groupId = "unknown";
                    label = "Не распознано";
                }
                else
                {
                    var match = plan.Index.Match(flow.Application, flow.Domain);
                    if (match.Group.Id == group.Id && match.Services.Count == 1)
                        service = match.Services[0].Name;
                }
            }
            return new TrafficRow
            {
                Direction = direction, Profile = profile, Group = groupId, Label = label, Service = service,
                App = flow.Service ? null : flow.Application
            };
        }

        /// <summary>
        /// Создать независимый экземпляр перед выдачей строк в интерфейс.
        /// </summary>
        /// <returns>Независимая копия строки.</returns>
        public TrafficRow Copy() => (TrafficRow)MemberwiseClone();
    }
}
