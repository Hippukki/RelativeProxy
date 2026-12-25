// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <summary>
    /// Редактор одного назначения. Сервисы, программы, домены, состав серверов и резерв сохраняются вместе.
    /// </summary>
    internal static class GroupWindow
    {
        /// <summary>
        /// Показать редактор и передать подтверждённый черновик общему обработчику.
        /// </summary>
        /// <param name="owner">Родительское окно.</param>
        /// <param name="data">Снимок настроек устройства.</param>
        /// <param name="original">Редактируемое назначение или отсутствие при создании.</param>
        /// <param name="apply">Подтверждение и сохранение проверенного снимка.</param>
        public static void Show(Form owner, ClientSettings data, RouteGroup original,
            Func<ClientSettings, string, bool> apply)
        {
            var catalog = ServiceCatalog.Read(data.Catalog);
            bool rest = original?.Id == ExitRoute.Default;
            var model = original ?? new RouteGroup();
            var eligible = data.Connections.Where(c => !data.Subscriptions.Any(s =>
                s.Id == c.Source && s.Expired(DateTimeOffset.UtcNow.ToUnixTimeSeconds()))).ToArray();
            using (var dialog = new EditorWindow(rest ? "Остальной трафик" :
                original == null ? "Новый маршрут" : "Изменить маршрут", "Проверить изменения", 748, 694))
            {
                var page = dialog.Body;
                page.SuspendLayout();
                TextBox name = null, domains = null, apps = null;
                CheckPicker services = null;
                CheckBox always = null;
                string[] Names(string kind) => model.Items.Where(m => m.Kind == kind).Select(m => m.Name).ToArray();
                if (!rest)
                {
                    name = page.Input("Название группы", model.Name ?? "", 80);
                    services = new CheckPicker(page, "Какие сервисы · поиск",
                        catalog.Services.Select(s => new KeyValuePair<string, string>(s.Id, s.Name)), Names("service"), 126);
                    page.Row(page.Button("Состав и ограничения набора", () =>
                    {
                        var id = services.Current ?? services.Values.FirstOrDefault();
                        if (id == null)
                            throw new DisplayError("Выделите сервис в списке.");
                        Prompt.Tell(dialog, "Состав сервиса", catalog.Get(id).Description());
                    }, Surface.Secondary, Glyph.Info));
                    domains = Lines(page, "Домены с поддоменами · по одному в строке", Names("domain"));
                    apps = Lines(page, "Программы Windows · по одному имени .exe в строке", Names("windows"));
                    page.Row(page.Button("Выбрать программы…", () => Browse(dialog, apps), Surface.Secondary, Glyph.Folder));
                    always = page.Check("Всегда напрямую · только для приложений, важнее доменов", model.AlwaysDirect);
                }

                var targets = new List<string> { "Напрямую", "Активный профиль", "VPN · новая группа серверов" };
                targets.AddRange(data.Pools.Select(p => "Группа серверов · " + p.Name));
                targets.AddRange(eligible.Select(c => RouteText.Profile(data, c)));
                int profileOffset = 3 + data.Pools.Count;
                int initial = model.Target == "direct" ? 0 : model.Target == "active" ? 1 : -1;
                if (model.Target == "profile")
                {
                    int i = Array.FindIndex(eligible, c => c.Id == model.Reference);
                    if (i >= 0)
                        initial = profileOffset + i;
                }
                if (model.Target == "pool")
                {
                    int i = data.Pools.FindIndex(p => p.Id == model.Reference);
                    if (i >= 0)
                        initial = i + 3;
                }
                var target = page.Choice("Через что подключаться", targets.ToArray(), initial);
                var content = new PageColumn(page.ScaleFactor);
                page.Append(content, 394);
                var action = page.Choice("Если основной выход недоступен", new[]
                {
                    "Только выбранные серверы, затем остановка",
                    "Остановить сразу при обрыве",
                    "Перейти напрямую · видимый IP изменится"
                }.Concat(eligible.Select(c => "Резерв · " + RouteText.Profile(data, c))).ToArray(),
                    model.Failure == "direct" ? 2 : model.Failure == "immediate" ? 1 :
                    model.Failure == "backup" ? BackupIndex(eligible, model.Backup) : 0);
                var impact = page.Note("", Theme.Amber);
                var pause = page.Check("Приостановить передачу, сохранив совпадение правила", model.Paused);
                CheckPicker picker = null;
                TextBox poolName = null;
                ComboBox pin = null;
                ServerPool currentPool = null;
                var locks = new List<string>();
                string pinKey = "";

                void Describe()
                {
                    var c = target.SelectedIndex >= profileOffset ? eligible[target.SelectedIndex - profileOffset] :
                        target.SelectedIndex == 1 ? data.Active : null;
                    var warning = c?.Server.IsProxy == true ? "Основной выход расходует трафик прокси. " : "";
                    if (action.SelectedIndex >= 3 && eligible[action.SelectedIndex - 3].Server.IsProxy)
                        warning += "Резерв расходует трафик платного прокси. ";
                    impact.Text = warning + (target.SelectedIndex == 0 ? "Будет виден IP обычной сети." :
                        action.SelectedIndex == 2 ? "При отказе изменится видимый IP." :
                        "После применения уже открытая передача может прерваться.");
                }

                void UpdatePins()
                {
                    string previous = pin.SelectedIndex >= 0 && pin.SelectedIndex < locks.Count ? locks[pin.SelectedIndex] : pinKey;
                    var ids = new HashSet<string>(picker.Values);
                    var candidates = eligible.Where(c => ids.Contains(c.Id)).ToArray();
                    var labels = new List<string> { "Автовыбор из отмеченных" };
                    locks.Clear();
                    locks.Add("");
                    foreach (var country in candidates.Select(c => c.Country).Where(s => s != null).Distinct())
                    {
                        locks.Add("country/" + country);
                        labels.Add("Только " + (Countries.Name(country) ?? country));
                    }
                    foreach (var server in candidates)
                    {
                        locks.Add("server/" + server.Id);
                        labels.Add("Закрепить · " + RouteText.Profile(data, server));
                    }
                    if (!locks.Contains(previous))
                    {
                        locks.Add(previous);
                        labels.Add("Закрепление недоступно · выберите замену");
                    }
                    pin.Items.Clear();
                    pin.Items.AddRange(labels.ToArray());
                    pin.SelectedIndex = locks.IndexOf(previous);
                }

                void ChangeTarget()
                {
                    int selected = target.SelectedIndex;
                    bool usePool = selected >= 2 && selected < profileOffset;
                    content.Visible = usePool;
                    action.Enabled = selected != 0;
                    if (always?.Checked == true)
                    {
                        target.SelectedIndex = 0;
                        target.Enabled = false;
                        pause.Checked = false;
                        pause.Enabled = false;
                    }
                    else
                        target.Enabled = pause.Enabled = true;
                    if (usePool)
                    {
                        content.SuspendLayout();
                        content.ClearPage();
                        currentPool = selected == 2 ? new ServerPool() : data.Pools[selected - 3];
                        poolName = content.Input("Название группы серверов", currentPool.Name ?? name?.Text ?? "", 80);
                        var affected = data.AllGroups.Where(g => g.Target == "pool" && g.Reference == currentPool.Id)
                            .Select(g => g.Name).ToArray();
                        if (affected.Length != 0)
                            content.Note("Общий набор · " + string.Join(", ", affected), Theme.Amber);
                        picker = new CheckPicker(content, "Разрешённые серверы · поиск",
                            eligible.Select(c => new KeyValuePair<string, string>(c.Id, RouteText.Profile(data, c))),
                            currentPool.Members, 120);
                        pin = content.Choice("Выбор выхода", Array.Empty<string>(), -1);
                        pinKey = currentPool.Pin != null ? "server/" + currentPool.Pin :
                            currentPool.Country != null ? "country/" + currentPool.Country : "";
                        UpdatePins();
                        picker.Changed = UpdatePins;
                        content.ResumeLayout(true);
                    }
                    Describe();
                }

                target.SelectedIndexChanged += (s, e) => ChangeTarget();
                action.SelectedIndexChanged += (s, e) => Describe();
                if (always != null)
                    always.CheckedChanged += (s, e) => ChangeTarget();
                ChangeTarget();
                page.ResumeLayout(true);
                dialog.Submit = () =>
                {
                    var next = data.Copy();
                    var item = SettingsCodec.Clone(model);
                    if (!rest)
                    {
                        item.Name = name.Text.Trim();
                        if (item.Name.Length == 0 || data.Groups.Any(g => g.Id != item.Id &&
                            item.Name.Equals(g.Name, StringComparison.OrdinalIgnoreCase)))
                            throw new DisplayError("Укажите уникальное название маршрута.");
                        var values = services.Values.Select(s => new RouteMember("service", s))
                            .Concat(domains.Lines.Where(l => !string.IsNullOrWhiteSpace(l))
                                .Select(l => new RouteMember("domain", RouteEntry.Domain(l))))
                            .Concat(apps.Lines.Where(l => !string.IsNullOrWhiteSpace(l))
                                .Select(l => new RouteMember("windows", RouteEntry.AppName(l))))
                            .Concat(item.Items.Where(i => i.Kind == "android"));
                        item.Items = values.GroupBy(m => m.Key).Select(g => g.First()).ToList();
                        if (item.Items.Count == 0)
                            throw new DisplayError("Добавьте сервис, домен или программу.");
                        item.AlwaysDirect = always.Checked;
                        if (item.AlwaysDirect && item.Items.Any(m => m.Kind == "domain" || m.Kind == "service"))
                            throw new DisplayError("Исключение «Всегда напрямую» действует только для программ.");
                    }
                    int choice = target.SelectedIndex;
                    if (choice < 0 || choice != 0 && action.SelectedIndex < 0)
                        throw new DisplayError("Укажите действующее подключение и поведение при отказе.");
                    item.Target = choice == 0 ? "direct" : choice == 1 ? "active" : choice < profileOffset ? "pool" : "profile";
                    item.Reference = choice >= profileOffset ? eligible[choice - profileOffset].Id : null;
                    item.Paused = pause.Checked;
                    if (item.Target == "pool")
                    {
                        var pool = SettingsCodec.Clone(currentPool);
                        pool.Name = poolName.Text.Trim();
                        if (pool.Name.Length == 0 || next.Pools.Any(p => p.Id != pool.Id &&
                            pool.Name.Equals(p.Name, StringComparison.OrdinalIgnoreCase)))
                            throw new DisplayError("Назовите группу серверов. У двух наборов должны быть разные названия.");
                        pool.Members = picker.Values.ToList();
                        if (pool.Members.Count == 0)
                            throw new DisplayError("Отметьте хотя бы один разрешённый сервер.");
                        var selected = locks[pin.SelectedIndex];
                        pool.Pin = selected.StartsWith("server/") ? selected.Substring(7) : null;
                        pool.Country = selected.StartsWith("country/") ? selected.Substring(8) : null;
                        if (pool.Pin != null && !pool.Members.Contains(pool.Pin) ||
                            pool.Country != null && !eligible.Any(c => pool.Members.Contains(c.Id) && c.Country == pool.Country))
                            throw new DisplayError("Выберите доступное закрепление. Страна не изменится автоматически.");
                        next.Pools.RemoveAll(p => p.Id == pool.Id);
                        next.Pools.Add(pool);
                        item.Reference = pool.Id;
                    }
                    int fail = choice == 0 ? 0 : action.SelectedIndex;
                    item.Failure = fail == 0 ? "stop" : fail == 1 ? "immediate" : fail == 2 ? "direct" : "backup";
                    item.Backup = fail >= 3 ? eligible[fail - 3].Id : null;
                    if (item.Backup != null && (item.Target == "profile" && item.Reference == item.Backup ||
                        item.Target == "active" && item.Backup == next.ActiveId ||
                        item.Target == "pool" && next.Pools.Single(p => p.Id == item.Reference).Members.Contains(item.Backup)))
                        throw new DisplayError("Резерв должен отличаться от основного выхода.");
                    if (rest)
                        next.Rest = item;
                    else
                    {
                        int position = next.Groups.FindIndex(g => g.Id == item.Id);
                        if (position < 0)
                            next.Groups.Add(item);
                        else
                            next.Groups[position] = item;
                    }
                    next.Single = false;
                    return apply(next, item.Id);
                };
                dialog.ShowDialog(owner);
            }
        }

        /// <summary>
        /// Найти ранее выбранный резерв без подстановки первого профиля при удалении.
        /// </summary>
        /// <param name="candidates">Доступные профили.</param>
        /// <param name="id">Постоянный идентификатор.</param>
        /// <returns>Индекс варианта либо −1 для отсутствующей записи.</returns>
        static int BackupIndex(ConnectionRecord[] candidates, string id)
        {
            int index = Array.FindIndex(candidates, c => c.Id == id);
            return index < 0 ? -1 : index + 3;
        }

        /// <summary>
        /// Создать многострочное поле ручных правил.
        /// </summary>
        /// <param name="body">Прокручиваемая часть редактора.</param>
        /// <param name="title">Заголовок для пользователя.</param>
        /// <param name="values">Исходные значения по одному на строку.</param>
        /// <returns>Многострочный редактор.</returns>
        static TextBox Lines(PageColumn body, string title, string[] values)
        {
            body.Note(title, Theme.Text, 14, true);
            return body.Append(new TextBox
            {
                Multiline = true, AcceptsReturn = true, Lines = values, WordWrap = false, ScrollBars = ScrollBars.Both,
                BackColor = Theme.Box, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle,
                AccessibleName = title, Font = Theme.Font(body.Px(15)), MaxLength = TrafficPlan.MaxBytes
            }, 76);
        }

        /// <summary>
        /// Добавить несколько имён программ без сохранения путей к файлам.
        /// </summary>
        /// <param name="owner">Родительское окно.</param>
        /// <param name="apps">Поле имён программ.</param>
        static void Browse(Form owner, TextBox apps)
        {
            using (var pick = new OpenFileDialog { Filter = "Программы Windows|*.exe", Multiselect = true })
                if (pick.ShowDialog(owner) == DialogResult.OK)
                    apps.Lines = apps.Lines.Concat(pick.FileNames.Select(p => Path.GetFileName(p))).Distinct().ToArray();
        }
    }
}
