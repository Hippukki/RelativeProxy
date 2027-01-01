// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Linq;

namespace RelativeProxy
{
    /// <remarks>Применение проверенных отчётов только к плану текущего процесса.</remarks>
    internal sealed partial class ConnectionService
    {
        /// <summary>
        /// Последние измерения по каждому выходу активной сессии.
        /// </summary>
        readonly Dictionary<string, ExitReading> checks = new Dictionary<string, ExitReading>();

        /// <summary>
        /// Подтверждённое сетевым процессом назначение каждой группы.
        /// </summary>
        readonly Dictionary<string, RouteDecision> decisions = new Dictionary<string, RouteDecision>();

        /// <summary>
        /// Краткоживущие записи фактических ответов. Очищаются при смене сеанса.
        /// </summary>
        readonly List<RouteObservation> observed = new List<RouteObservation>();

        /// <summary>
        /// Профили, фактически закрытые сетевым процессом по лимиту.
        /// </summary>
        readonly HashSet<string> capped = new HashSet<string>();

        /// <summary>
        /// Последние подтверждённые измерения, доступные для обзора и проверки правил.
        /// </summary>
        public IReadOnlyDictionary<string, ExitReading> Checks => checks;

        /// <summary>
        /// Назначения, уже применённые в ядре.
        /// </summary>
        public IReadOnlyDictionary<string, RouteDecision> Decisions => decisions;

        /// <summary>
        /// Недавние наблюдения для сопоставления с прогнозом.
        /// </summary>
        public IReadOnlyList<RouteObservation> Observed => observed;

        /// <summary>
        /// Фактически закрытые профили.
        /// </summary>
        public ISet<string> Capped => capped;

        /// <summary>
        /// Страна исходной сети для карты.
        /// </summary>
        public string OriginCountry { get; private set; }

        /// <summary>
        /// Изменение назначения группы, null для всех групп.
        /// </summary>
        public event Action<string> RouteChanged;

        /// <summary>
        /// Изменение измерения выхода, null для пересмотра всех выходов.
        /// </summary>
        public event Action<string> ReadingChanged;

        /// <summary>
        /// Проверенное сообщение текущего процесса для моста Chrome.
        /// </summary>
        public event Action<string> BrowserMessage;

        /// <summary>
        /// Применить сообщение сетевого процесса к состоянию сеанса.
        /// </summary>
        /// <param name="kind">Код сообщения.</param>
        /// <param name="message">Данные сообщения.</param>
        internal void Report(string kind, string message)
        {
            if (kind == "TRACE")
            {
                Diagnostic trace;
                if (Diagnostic.TryDecode(message, out trace))
                    journal.Add(trace);
                return;
            }
            if (Active == null || Disconnecting && !SessionStatus.IsTerminal(kind))
                return;
            switch (kind)
            {
                case "CAPS":
                    UpdateBlockedProfiles(message);
                    break;
                case "ORIGIN":
                    OriginCountry = message;
                    break;
                case "READING":
                    UpdateReading(message);
                    break;
                case "OBSERVED":
                    AddObservations(message);
                    break;
                case "PROBING":
                    if (!Active.Groups.ContainsKey(message))
                        break;
                    decisions.Remove(message);
                    RouteChanged?.Invoke(message);
                    if (message == ExitRoute.Default && Status.Code == "ONLINE")
                        SetStatus("ONLINE", "Подключено", "Проверка общего маршрута…");
                    break;
                case "ROUTE":
                    UpdateRoute(message);
                    break;
                case "BROWSER":
                    BrowserMessage?.Invoke(message);
                    break;
                default:
                    UpdateSessionStatus(kind, message);
                    break;
            }
        }

        /// <summary>
        /// Удалить устаревшие показания по остановленным подключениям.
        /// </summary>
        /// <param name="message">Ключи профилей с достигнутым лимитом через запятую.</param>
        void UpdateBlockedProfiles(string message)
        {
            capped.Clear();
            capped.UnionWith(message.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries));
            foreach (var id in capped)
                checks.Remove(id);
            ReadingChanged?.Invoke(null);
            if (capped.Count > 0)
                journal.Add(EventId.TrafficStopped);
        }

        /// <summary>
        /// Обновить сведения о проверенном выходе по его постоянному ключу.
        /// </summary>
        /// <param name="message">Ключ выхода, задержка и сведения об IP либо причина сбоя.</param>
        void UpdateReading(string message)
        {
            var fields = message.Split('|');
            if (fields.Length != 3 || !int.TryParse(fields[1], out var milliseconds))
                return;
            var id = fields[0];
            var reading = ExitReading.Decode(milliseconds, fields[2]);
            checks.TryGetValue(id, out var previous);
            checks[id] = reading;
            // Повторные проверки одного выхода не должны вытеснять другие события из журнала.
            bool changed = reading.Available ? previous is { Available: false } :
                previous?.Failure != reading.Failure || previous?.StatusCode != reading.StatusCode;
            if (changed)
            {
                var profile = Active.FindProfile(id);
                if (profile != null || id == ExitRoute.Direct)
                    journal.ExitCheck(reading, profile?.Server.IsProxy, profile?.Name);
            }
            ReadingChanged?.Invoke(id);
        }

        /// <summary>
        /// Хранить в памяти только последние подтверждённые ответы для проверки маршрута.
        /// </summary>
        /// <param name="message">Кодированный набор наблюдений сетевого процесса.</param>
        void AddObservations(string message)
        {
            const int capacity = 256;
            observed.AddRange(SettingsCodec.Read<RouteObservation[]>(Convert.FromBase64String(message)));
            if (observed.Count > capacity)
                observed.RemoveRange(0, observed.Count - capacity);
        }

        /// <summary>
        /// Применить подтверждённый выбор и объяснить смену выхода в журнале.
        /// </summary>
        /// <param name="message">Ключ группы, новый выход и причина решения.</param>
        void UpdateRoute(string message)
        {
            if (!RouteReport.TryRead(message, Active.Settings.Revision, out var groupId, out var decision) ||
                !Active.Groups.TryGetValue(groupId, out var group))
                return;
            var chosen = decision.Selected;
            bool stopped = chosen == ExitRoute.Block;
            decisions.TryGetValue(groupId, out var previousDecision);
            var previous = previousDecision?.Selected;
            decisions[groupId] = decision;
            RouteChanged?.Invoke(groupId);
            if (groupId == ExitRoute.Default && Status.Code == "ONLINE")
                SetStatus("ONLINE", "Подключено", SessionSummary("Общий маршрут проверяется"));
            if (stopped && previous != null && capped.Contains(previous))
                checks.Remove(previous);

            if (previous == null && !stopped)
                return;
            string transition = previous == chosen ? ExitName(chosen) : ExitName(previous) + " → " + ExitName(chosen);
            string interruption = !stopped && previous != null && previous != ExitRoute.Block
                ? " Выход изменился. Открытая передача может прерваться." : "";
            journal.RouteChanged(group.Name + " · " + transition + ". " + decision.Reason + interruption, stopped);
        }

        /// <summary>
        /// Найти безопасную подпись для записи о переключении.
        /// </summary>
        /// <param name="id">Ключ профиля или служебного выхода. При первой проверке отсутствует.</param>
        /// <returns>Имя или описание состояния без данных доступа.</returns>
        string ExitName(string id)
        {
            if (id == null)
                return "Первичная проверка";
            if (id == ExitRoute.Direct)
                return "Напрямую";
            if (id == ExitRoute.Block)
                return "Остановлено";
            return Active.FindProfile(id)?.Name ?? "Нет выбора";
        }

        /// <summary>
        /// Назвать остановленное направление и дать следующее действие по подтверждённой причине.
        /// </summary>
        /// <param name="failed">Группы с отказом в данном цикле.</param>
        /// <returns>Краткая подсказка для карточки сеанса.</returns>
        string FailureSummary(ISet<string> failed)
        {
            var groups = Active.Groups.Values.Where(group => failed.Contains(group.Id)).ToArray();
            if (groups.Length == 1 && decisions.TryGetValue(groups[0].Id, out var decision) &&
                decision.Selected == ExitRoute.Block)
            {
                if (decision.AccountingUnavailable)
                    return groups[0].Name + " · проверьте хранилище и переподключитесь.";
                if (decision.LimitedProfile != null)
                    return decision.StopReason(Active.Settings);
                return groups[0].Name + " · " + decision.Reason;
            }
            return string.Join(", ", groups.Select(group => group.Name)) + " · Откройте группу для проверки.";
        }

        /// <summary>
        /// Сопоставить этапы подключения, сбои и восстановление с заголовком окна и журналом.
        /// </summary>
        /// <param name="kind">Код сообщения.</param>
        /// <param name="message">Данные сообщения.</param>
        void UpdateSessionStatus(string kind, string message)
        {
            switch (kind)
            {
                case "PARTIAL":
                    var failed = new HashSet<string>(message.Split(','));
                    SetStatus(kind, "Часть маршрутов недоступна", FailureSummary(failed));
                    break;
                case "STAGE":
                    journal.Add(EventId.WorkerConnected);
                    SetStatus(kind, "Подготовка", message);
                    break;
                case "GUARD":
                    journal.Add(EventId.WfpArmed);
                    SetStatus(kind, "Прямой выход закрыт", message);
                    break;
                case "AUTH":
                    journal.Add(EventId.ProxyAccepted);
                    SetStatus(kind, "Вход выполнен", message);
                    break;
                case "STARTING":
                    if (Status.Code != "STARTING")
                        journal.Add(EventId.TunnelReady);
                    SetStatus(kind, "Подключение", message);
                    break;
                case "ONLINE":
                    journal.Add(EventId.Online);
                    SetStatus(kind, "Подключено", SessionSummary(message));
                    break;
                case "DEGRADED":
                    journal.Add(EventId.Degraded);
                    SetStatus(kind, "Связь не подтверждена", message);
                    break;
                default:
                    UpdateStoppedSession(kind, message);
                    break;
            }
        }

        /// <summary>
        /// Отделить штатную остановку от ошибок процесса и действующей блокировки.
        /// </summary>
        /// <param name="kind">Тип события сетевого процесса.</param>
        /// <param name="message">Безопасное пояснение к состоянию.</param>
        void UpdateStoppedSession(string kind, string message)
        {
            switch (kind)
            {
                case "HELD":
                    MarkSessionStopped();
                    journal.Add(EventId.AccessBlocked);
                    SetStatus(kind, "Выход заблокирован", message);
                    break;
                case "UNSAFE":
                    MarkSessionStopped();
                    journal.Add(EventId.ProtectionUnverified);
                    SetStatus(kind, "Защита не подтверждена", message);
                    break;
                case "STOPPED":
                    journal.Add(EventId.Stopped);
                    NeedsRecovery = false;
                    SetStatus("OFF", "Отключено", message);
                    break;
                case "RECOVER":
                    journal.Add(EventId.RecoveryRequired);
                    NeedsRecovery = true;
                    SetStatus(kind, "Проверьте блокировку", message);
                    break;
                case "ERROR":
                    journal.Add(EventId.SessionFailed);
                    SetStatus(kind, "Ошибка подключения", message);
                    break;
            }
        }

        /// <summary>
        /// Показать фактическое общее назначение, не подменяя его сохранённым черновиком.
        /// </summary>
        /// <param name="fallback">Сообщение ядра до получения маршрута.</param>
        /// <returns>Подпись текущего сеанса.</returns>
        string SessionSummary(string fallback)
        {
            if (!decisions.TryGetValue(ExitRoute.Default, out var decision))
                return fallback;
            return "Остальной трафик · " + ExitName(decision.Selected);
        }

        /// <summary>
        /// При аварии ядра не выдавать предыдущие результаты за работающие выходы.
        /// </summary>
        void MarkSessionStopped()
        {
            OriginCountry = null;
            checks.Clear();
            observed.Clear();
            foreach (var group in Active.Groups.Values)
                decisions[group.Id] = new RouteDecision(ExitRoute.Block, "Сетевой модуль остановлен. Переподключитесь.");
            ReadingChanged?.Invoke(null);
            RouteChanged?.Invoke(null);
        }

        /// <summary>
        /// Сбросить временные результаты проверок, наблюдений и блокировок между подключениями.
        /// </summary>
        void ClearSessionReadings()
        {
            OriginCountry = null;
            checks.Clear();
            decisions.Clear();
            observed.Clear();
            capped.Clear();
        }
    }
}
