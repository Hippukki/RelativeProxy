// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace RelativeProxy
{
    /// <summary>
    /// Настройка назначений с показом текущего и будущего выхода, проверкой ядра и отменой.
    /// </summary>
    internal sealed partial class RoutesViewModel : ObservableObject
    {
        /// <summary>
        /// Клиент, принимающий проверенную конфигурацию.
        /// </summary>
        readonly MainViewModel client;

        /// <summary>
        /// Ревизия, по которой построены строки.
        /// </summary>
        ClientSettings data;

        /// <summary>
        /// План работающего сеанса, с которым сопоставлены сохранённые строки.
        /// </summary>
        SessionPlan active;

        /// <summary>
        /// Группы, для которых можно показывать решения ядра до переподключения.
        /// </summary>
        HashSet<string> liveGroups;

        /// <summary>
        /// Одна предшествующая ревизия для отмены.
        /// </summary>
        ClientSettings undo;

        /// <summary>
        /// Панели приложения.
        /// </summary>
        SheetHost Host => client.Sheets;

        /// <summary>
        /// Правило по умолчанию.
        /// </summary>
        [ObservableProperty] private RouteRow rest;

        /// <summary>
        /// Обычные группы.
        /// </summary>
        [ObservableProperty] private RouteRow[] groups;

        /// <summary>
        /// Безусловные исключения для приложений.
        /// </summary>
        [ObservableProperty] private RouteRow[] exceptions;

        /// <summary>
        /// Показать действие отмены.
        /// </summary>
        [ObservableProperty] private bool canUndo;

        /// <summary>
        /// Ранее сохранённые группы временно не применяются.
        /// </summary>
        [ObservableProperty] private bool single;

        /// <summary>
        /// Ядро работает с другим снимком.
        /// </summary>
        public bool Running => client.Running != null;

        /// <summary>
        /// Построить список групп и исключений.
        /// </summary>
        /// <param name="owner">Активный клиент.</param>
        public RoutesViewModel(MainViewModel owner)
        {
            client = owner;
            Refresh();
        }

        /// <summary>
        /// Изменить только показания при том же наборе правил.
        /// </summary>
        /// <param name="changed">Ключ изменившегося назначения, если пришло одно событие.</param>
        public void Refresh(string changed = null)
        {
            if (data != client.Settings || active != client.Connection.Active)
            {
                data = client.Settings;
                active = client.Connection.Active;
                Single = data.Single;
                var saved = client.Pending ? new SessionPlan(data) : active;
                var catalog = saved?.Catalog ?? ServiceCatalog.Read(data.Catalog);
                liveGroups = active?.Groups.Keys.Where(id => active.SameConditions(saved, id)).ToHashSet();
                RouteRow Row(RouteGroup group, int index) => new(group, group.Id == ExitRoute.Default ?
                    "При отсутствии правила" : RouteText.Items(catalog, group), Host.Command(() => Edit(group)),
                    group.Id == ExitRoute.Default ? null : Host.Command(() => Menu(group)))
                { First = index == 0 };
                Rest = Row(data.Rest, 0);
                Groups = data.Groups.Where(group => !group.AlwaysDirect).Select(Row).ToArray();
                Exceptions = data.Groups.Where(group => group.AlwaysDirect).Select(Row).ToArray();
                changed = null;
            }
            foreach (var row in Groups.Concat(Exceptions).Prepend(Rest))
                if (changed == null || row.Group.Id == changed)
                    UpdateRow(row);
            CanUndo = undo != null;
        }

        /// <summary>
        /// Показать запланированный выход и назначение, подтверждённое сетевым процессом.
        /// </summary>
        /// <param name="row">Обновляемая группа.</param>
        void UpdateRow(RouteRow row)
        {
            var group = row.Group;
            var connection = group.Target == "active" ? data.Active :
                data.Connections.Find(profile => profile.Id == group.Reference && group.Target == "profile");
            bool direct = group.Target == "direct";
            bool proxy = connection?.Server.IsProxy == true;
            bool missing = (group.Target == "profile" || group.Target == "active") && connection == null;
            bool paused = group.Paused || missing;
            string title = paused ? "Приостановлено" : TargetTitle(group, connection);
            string detail = connection == null || paused ? RouteText.Target(data, group) :
                (group.Target == "active" ? "Активный · " : "") + connection.Name;
            if (direct && !group.AlwaysDirect && !paused)
                detail = "Обычная сеть";
            if (active != null)
            {
                if (data.Single && !group.AlwaysDirect && !active.Groups.ContainsKey(group.Id))
                    detail += " · Группа выключена";
                else if (!liveGroups.Contains(group.Id))
                    // При узком окне WPF обрезает правую часть подписи.
                    detail = "После переподключения · " + detail;
                else
                    detail += " · Сейчас: " + (client.Decisions.TryGetValue(group.Id, out var decision)
                        ? Current(decision.Selected) : "Проверка…");
            }
            var target = paused
                ? RouteLabel.Problem(title, detail)
                : new RouteLabel(title, detail,
                    RouteText.Accent(direct, proxy), connection?.Country);
            string summary = group.Id == ExitRoute.Default ? "" : "Правил · " + group.Items.Count;
            row.Update(target, summary);
        }

        /// <summary>
        /// Отделить смешанные наборы от полностью прокси- или VPN-групп.
        /// </summary>
        /// <param name="group">Сохранённое назначение.</param>
        /// <param name="connection">Конкретный сервер, если он задан.</param>
        /// <returns>Вид подключения без обещания конкретного выхода.</returns>
        string TargetTitle(RouteGroup group, ConnectionRecord connection)
        {
            if (group.Target == "direct")
                return "Напрямую";
            if (connection != null)
                return connection.Server.IsProxy ? "Прокси" : "VPN";
            var pool = data.Pools.Find(item => item.Id == group.Reference);
            if (pool == null)
                return "Нет назначения";
            var members = new HashSet<string>(pool.Members);
            var types = data.Connections.Where(item => members.Contains(item.Id))
                .Select(item => item.Server.IsProxy).Distinct().Take(2).ToArray();
            if (types.Length != 1)
                return "Группа серверов";
            return types[0] ? "Прокси" : "VPN";
        }

        /// <summary>
        /// Подписать выход отдельно от сохранённой настройки.
        /// </summary>
        /// <param name="output">Назначение, полученное от ядра.</param>
        /// <returns>Краткое имя работающего направления.</returns>
        string Current(string output)
        {
            if (output == ExitRoute.Direct)
                return "Напрямую";
            if (output == ExitRoute.Block)
                return "Остановлено";
            return active.FindProfile(output)?.Name ?? "Сервер изменился";
        }

        /// <summary>
        /// Выбрать действие для конкретной группы.
        /// </summary>
        /// <param name="group">Объект выбранной ревизии.</param>
        /// <returns>Завершение работы с группой.</returns>
        async Task Menu(RouteGroup group)
        {
            var sheet = new SheetViewModel(group.Name, "Закрыть") { ShowCancel = false };
            sheet.Note("Правил · " + group.Items.Count);
            sheet.Add(Host.Action("Изменить", "Pencil", () => { Host.Close(sheet); return Edit(group); }));
            sheet.Add(Host.Action("Проверить маршрут", "Search", () => { Host.Close(sheet); return client.VerifyRoute(group); }));
            sheet.Add(Host.Action("Удалить", "Trash2", async () =>
            {
                var next = data.Copy();
                next.Groups.RemoveAll(item => item.Id == group.Id);
                next.Catalog = client.Catalog.Directory.Pin(next);
                if (await Apply(next, null))
                    Host.Close(sheet);
            }, tone: "Rose"));
            await Host.Open(sheet);
        }

        /// <summary>
        /// Проверить, осталась ли группа активной сессии в сохранённых настройках.
        /// </summary>
        /// <param name="id">Ключ группы.</param>
        /// <returns>Редактирование либо сообщение об удалении.</returns>
        public Task Open(string id)
        {
            var group = data.AllGroups.FirstOrDefault(candidate => candidate.Id == id);
            return group != null ? Edit(group) : Host.Tell("Маршрут изменился",
                "Группа была удалена. Текущий сеанс использует прежние правила до отключения.");
        }

        /// <summary>
        /// Открыть черновик назначения.
        /// </summary>
        /// <param name="group">Изменяемая или новая группа.</param>
        /// <returns>Завершение работы с черновиком.</returns>
        public async Task Edit(RouteGroup group)
        {
            try
            { await Host.Open(new GroupEditor(client, group, Apply).Sheet); }
            catch (Exception ex) { client.Warn(DisplayError.SafeMessage(ex)); }
        }

        /// <summary>
        /// Применить настройки после подтверждения и проверки sing-box вне UI-потока.
        /// </summary>
        /// <param name="next">Изменённый снимок.</param>
        /// <param name="focus">Изменённая группа.</param>
        /// <returns>Настройки записаны.</returns>
        internal async Task<bool> Apply(ClientSettings next, string focus)
        {
            var editor = Host.Current;
            var previous = data;
            if (!await RouteReview.Confirm(client, previous, next, focus))
                return false;
            try
            {
                await Task.Run(() =>
                {
                    var plan = new SessionPlan(next);
                    using var engine = new Engine();
                    engine.Start(TunnelConfig.Managed(plan.Servers, plan.Routes, new EnginePorts()), true);
                });
            }
            catch (Exception error)
            {
                throw new DisplayError("Сетевой модуль не принял изменения. Прежние правила сохранены. " + DisplayError.SafeMessage(error));
            }
            if (editor?.Closed == true || client.Settings != previous)
                return false;
            await client.SaveAsync(next);
            undo = previous;
            CanUndo = true;
            return true;
        }

        /// <summary>
        /// Развернуть правила вместо одного сервера.
        /// </summary>
        /// <returns>Результат подтверждения.</returns>
        [RelayCommand]
        private Task Resume()
        {
            var next = data.Copy();
            next.Single = false;
            return Host.Command(() => Apply(next, null)).ExecuteAsync(null);
        }

        /// <summary>
        /// Вернуть предыдущую конфигурацию с проверкой текущей ревизии.
        /// </summary>
        /// <returns>Окончание проверки.</returns>
        [RelayCommand]
        private Task Undo()
        {
            if (undo == null)
                return Task.CompletedTask;
            var earlier = undo.Copy();
            earlier.Revision = data.Revision;
            return Host.Command(() => Apply(earlier, null)).ExecuteAsync(null);
        }

        /// <summary>
        /// Открыть каталог сервисов.
        /// </summary>
        /// <returns>Окончание работы с каталогом.</returns>
        [RelayCommand]
        private Task Catalog() => client.ShowCatalog();

        /// <summary>
        /// Описать порядок разрешения пересечений.
        /// </summary>
        /// <returns>Завершение чтения.</returns>
        [RelayCommand]
        private Task Priority()
        {
            var sheet = new SheetViewModel("Порядок правил") { ShowCancel = false };
            sheet.Note("«Всегда напрямую» имеет приоритет. Затем учитывается самый точный домен, правило программы " +
                "и общий маршрут. Если программа не распознана, защищённый трафик может быть остановлен.");
            var source = client.Running ?? data;
            if (source.Groups.Count != 0 && TransferSelection.SupportsLegacyRules(source))
            {
                sheet.Add(Host.Action("Списки маршрутов", "List", () =>
                {
                    Host.Close(sheet);
                    return Host.Open(new LegacyLists(Host, source.LegacyPlan(), Running ? null : SaveLists).Sheet);
                }, Running ? "Просмотр правил действующего сеанса" : "Через прокси и напрямую"));
            }
            return Host.Open(sheet);
        }

        /// <summary>
        /// Применить совместимый план с той же проверкой, что и у групп.
        /// </summary>
        /// <param name="plan">Черновик двух списков.</param>
        /// <returns>Завершение проверки и записи.</returns>
        private Task<bool> SaveLists(TrafficPlan plan)
        {
            var next = data.Copy();
            next.SetLegacyRules(plan);
            var prior = data.AllGroups.ToDictionary(group => group.Id);
            foreach (var group in next.AllGroups)
            {
                if (!prior.TryGetValue(group.Id, out var saved)) continue;
                group.GroupIcon = saved.GroupIcon;
                group.GroupColor = saved.GroupColor;
            }
            return Apply(next, null);
        }

        /// <summary>
        /// Общие группы серверов доступны также без открытия отдельного правила.
        /// </summary>
        /// <returns>Окончание редактирования.</returns>
        [RelayCommand]
        private async Task Pools()
        {
            var sheet = new SheetViewModel("Группы серверов", "Готово") { ShowCancel = false };
            void List()
            {
                sheet.Items.Clear();
                sheet.Add(Host.Action("Создать группу серверов", "Plus", () => Change(new ServerPool())));
                foreach (var pool in data.Pools)
                    sheet.Add(Host.Action(pool.Name, "Layers", () => Change(pool), "Серверов · " + pool.Members.Count));
            }
            async Task Change(ServerPool pool)
            {
                var editor = new ServerPoolEditor(data, ServerPoolEditor.Eligible(data), pool, "");
                var form = new SheetViewModel("Группа серверов", "Проверить изменения", true);
                foreach (var item in editor.Fields)
                    form.Add(item);
                form.Submit = () =>
                {
                    var next = data.Copy();
                    editor.ApplyTo(next);
                    return Apply(next, null);
                };
                if (await Host.Open(form))
                    List();
            }
            List();
            await Host.Open(sheet);
        }
    }
}
