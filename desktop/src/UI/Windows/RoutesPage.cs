// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <summary>
    /// Список групп, общий маршрут и каталог с предварительным просмотром решений.
    /// </summary>
    internal sealed class RoutesPage : PageColumn
    {
        /// <summary>
        /// Последний подтверждённый снимок редактора.
        /// </summary>
        ClientSettings data;

        /// <summary>
        /// Снимок для отмены последней подтверждённой правки.
        /// </summary>
        ClientSettings undo;

        /// <summary>
        /// Получатель сохранённой ревизии для обновления других разделов.
        /// </summary>
        readonly Action<ClientSettings> saved;

        /// <summary>
        /// Измерения текущего сеанса.
        /// </summary>
        readonly IReadOnlyDictionary<string, ExitReading> checks;

        /// <summary>
        /// Текущий выбор ядра по группам.
        /// </summary>
        readonly IReadOnlyDictionary<string, string> exits;

        /// <summary>
        /// Список реальных ответов, доступный только до отключения.
        /// </summary>
        readonly IReadOnlyList<RouteObservation> observed;

        /// <summary>
        /// Признак работающего туннеля.
        /// </summary>
        readonly bool running;

        /// <summary>
        /// Создать раздел управления маршрутами.
        /// </summary>
        /// <param name="scale">Масштаб интерфейса.</param>
        /// <param name="settings">Согласованный снимок настроек.</param>
        /// <param name="running">Признак работы сетевой сессии.</param>
        /// <param name="checks">Последние результаты проверок выходов.</param>
        /// <param name="exits">Назначения, уже подтверждённые ядром.</param>
        /// <param name="observed">События с ответами за текущий сеанс.</param>
        /// <param name="saved">Действие после сохранения новой версии.</param>
        public RoutesPage(float scale, ClientSettings settings, bool running,
            IReadOnlyDictionary<string, ExitReading> checks, IReadOnlyDictionary<string, string> exits,
            IReadOnlyList<RouteObservation> observed, Action<ClientSettings> saved) : base(scale)
        {
            data = settings;
            this.checks = checks;
            this.exits = exits;
            this.observed = observed;
            this.running = running;
            this.saved = saved;
            Render();
        }

        /// <summary>
        /// Обновить раздел, сохранив назначения неактивного режима.
        /// </summary>
        void Render()
        {
            SuspendLayout();
            ClearPage();
            var catalog = ServiceCatalog.Read(data.Catalog);
            Row(Button("Добавить", () => Edit(null), Surface.Main, Glyph.Plus),
                Button("Каталог", () => Catalog(catalog), Surface.Secondary, Glyph.Apps));
            if (data.Single)
            {
                Note("Сейчас выбран режим одного подключения. Группы сохранены. " +
                    "Безусловные исключения продолжают действовать.", Theme.Amber);
                Row(Button("Вернуться к правилам", () => { var next = data.Copy(); next.Single = false; Apply(next, null); }));
            }
            if (running)
                Note("Просмотр не переключает трафик. Сохранённые изменения применятся при следующем подключении.", Theme.Amber);
            foreach (var group in new[] { data.Rest }.Concat(data.Groups))
            {
                Note(group.Name, Theme.Text, 17, true);
                if (group != data.Rest)
                    Note(RouteText.Items(catalog, group), Theme.Soft);
                string description = RouteText.Target(data, group);
                if (running && exits.TryGetValue(group.Id, out string actual))
                    description += "    ·    " + (actual == ExitRoute.Direct ? "Напрямую" : actual == ExitRoute.Block ?
                        "Остановлено" : data.Connections.Find(connection => connection.Id == actual)?.Name ?? "Сервер изменился");
                Note(description, group.Paused ? Theme.Amber : Theme.Mint);
                var actions = new List<Control> { Button("Изменить", () => Edit(group), Surface.Secondary, Glyph.Edit) };
                if (group != data.Rest)
                {
                    actions.Add(Button("Проверить", () => Verify(group), Surface.Secondary, Glyph.Pulse));
                    actions.Add(Button("Удалить", () =>
                    {
                        var next = data.Copy();
                        next.Groups.RemoveAll(item => item.Id == group.Id);
                        Apply(next, null);
                    }, Surface.Bare, Glyph.Remove));
                    actions[actions.Count - 1].ForeColor = Theme.Rose;
                }
                Row(actions.ToArray());
            }
            if (undo != null)
                Row(Button("Отменить последнее изменение", () =>
                {
                    var earlier = undo.Copy();
                    earlier.Revision = data.Revision;
                    Apply(earlier, null);
                }, Surface.Secondary, Glyph.Undo));
            Note("Сначала применяется «Всегда напрямую», затем самый точный домен, " +
                "обычное правило программы и общий маршрут. " +
                "При неизвестном приложении защищённый трафик может быть остановлен.");
            ResumeLayout(true);
        }

        /// <summary>
        /// Перейти с обзора к актуальной версии конкретного назначения.
        /// </summary>
        /// <param name="id">Ключ открываемой группы.</param>
        public void Open(string id)
        {
            var group = data.AllGroups.FirstOrDefault(candidate => candidate.Id == id);
            if (group == null)
                Prompt.Tell(FindForm(), "Маршрут изменился", "Группа была удалена. Текущий сеанс использует прежние правила до отключения.");
            else
                Edit(group);
        }

        /// <summary>
        /// Открыть единый редактор условий и назначения.
        /// </summary>
        /// <param name="group">Пользовательская группа или общий маршрут.</param>
        void Edit(RouteGroup group) => GroupWindow.Show(FindForm(), data, group, Apply);

        /// <summary>
        /// Показать безопасный прогноз, не отправляя запрос на введённый адрес.
        /// </summary>
        /// <param name="group">Пользовательская группа или общий маршрут.</param>
        public void Verify(RouteGroup group = null)
        {
            var match = RouteInspector.Show(FindForm(), data, group, running, checks, exits, observed);
            if (match != null)
                Edit(match);
        }

        /// <summary>
        /// Проверить итоговую конфигурацию ядром до сохранения. Ошибка не меняет действующие правила.
        /// </summary>
        /// <param name="next">Проверяемый черновик.</param>
        /// <param name="focus">Ключ редактируемой группы при наличии.</param>
        /// <returns>Истина после подтверждения и сохранения.</returns>
        bool Apply(ClientSettings next, string focus)
        {
            if (!RouteReview.Confirm(FindForm(), data, next, focus, running))
                return false;
            var plan = new SessionPlan(next);
            using (var engine = new Engine())
                engine.Start(TunnelConfig.Managed(plan.Servers, plan.Routes, new EnginePorts()), true);
            UserSettings.Save(next);
            undo = data;
            data = next;
            saved(next);
            Render();
            return true;
        }

        /// <summary>
        /// Показать наборы, встроенное обновление и возможность загрузки новой версии из файла.
        /// </summary>
        /// <param name="catalog">Принятая версия каталога.</param>
        void Catalog(ServiceCatalog catalog)
        {
            using (var form = new EditorWindow("Каталог сервисов · " + catalog.Version, "Закрыть", 672, 668))
            {
                var body = form.Body;
                body.Row(body.Button("Обновить из файла", () =>
                {
                    using (var picker = new OpenFileDialog { Filter = "Каталог JSON|*.json", CheckFileExists = true })
                    {
                        if (picker.ShowDialog(form) != DialogResult.OK)
                            return;
                        if (new FileInfo(picker.FileName).Length > ServiceCatalog.MaxBytes)
                            throw new DisplayError("Файл каталога превышает 1 МиБ.");
                        var text = File.ReadAllText(picker.FileName, new UTF8Encoding(false, true));
                        if (UpdateCatalog(form, catalog, text))
                            form.Close();
                    }
                }, Surface.Main, Glyph.Folder));
                if (ServiceCatalog.Read(null).Version > catalog.Version)
                    body.Row(body.Button("Проверить новую встроенную версию", () =>
                    {
                        if (UpdateCatalog(form, catalog, ServiceCatalog.BuiltIn))
                            form.Close();
                    }));
                foreach (var service in catalog.Services)
                    body.Note(service.Description());
                form.ShowDialog(FindForm());
            }
        }

        /// <summary>
        /// Перечислить добавленные и исключённые условия, затем разрешить конфликты обычным редактором.
        /// </summary>
        /// <param name="owner">Родительское окно.</param>
        /// <param name="catalog">Принятая версия каталога.</param>
        /// <param name="text">Текст JSON без сетевого запроса.</param>
        /// <returns>Истина при успешном обновлении каталога.</returns>
        bool UpdateCatalog(Form owner, ServiceCatalog catalog, string text)
        {
            var proposed = ServiceCatalog.Read(text);
            var changes = catalog.DescribeUpdate(data, proposed);
            using (var review = new EditorWindow("Изменения каталога", "Далее"))
            {
                review.Body.Note(changes);
                review.Body.Note("Ручные правила сохранятся. Пересечения потребуют явного выбора.", Theme.Mint);
                if (review.ShowDialog(owner) != DialogResult.OK)
                    return false;
            }
            var next = data.Copy();
            next.Catalog = text;
            return Apply(next, null);
        }
    }
}
