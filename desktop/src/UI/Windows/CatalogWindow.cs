// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.IO;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <summary>
    /// Поиск, состояние источника и независимое подтверждение смены назначений.
    /// </summary>
    internal sealed class CatalogWindow : EditorWindow
    {
        /// <summary>
        /// Репозиторий выпусков текущего пользователя.
        /// </summary>
        readonly CatalogStore store;

        /// <summary>
        /// Снимок при открытии. Хранилище повторно проверит редакцию перед записью.
        /// </summary>
        readonly ClientSettings saved;

        /// <summary>
        /// Версия в работающем ядре, если оно запущено.
        /// </summary>
        readonly ClientSettings applied;

        /// <summary>
        /// Общая проверка конфликтов, последствий, конфигурации ядра и записи настроек.
        /// </summary>
        readonly Func<ClientSettings, bool> apply;

        /// <summary>
        /// Создаёт окно управления из раздела маршрутов.
        /// </summary>
        /// <param name="settings">Настройки редактора.</param>
        /// <param name="session">Снимок активного сеанса.</param>
        /// <param name="accept">Подтверждение рабочего плана.</param>
        /// <param name="source">Изолированный источник для просмотра и тестов.</param>
        public CatalogWindow(ClientSettings settings, ClientSettings session, Func<ClientSettings, bool> accept,
            CatalogStore source = null) : base("Каталог сервисов", "Закрыть", 695, 660)
        {
            store = source ?? CatalogStore.Local;
            saved = settings;
            applied = session;
            apply = accept;
            Render();
        }

        /// <summary>
        /// Показывает отдельно выбранные правила и полученную версию для поиска.
        /// </summary>
        void Render()
        {
            Body.ClearPage();
            var index = store.Directory;
            var active = ServiceCatalog.Versions(applied ?? saved);
            string success = store.Success == 0 ? "ещё не было" :
                DateTimeOffset.FromUnixTimeSeconds(store.Success).LocalDateTime.ToString("g");
            Body.Section("V2Fly · " + index.Release.Tag, Body.Button("Проверить сейчас", CheckNow, Surface.Link));
            Body.Note((applied == null ? "Сохранено · " : "В сеансе · ") + active +
                (applied != null && applied.Catalog != saved.Catalog ? "\nПосле подключения · " + ServiceCatalog.Versions(saved) : ""), Theme.Text);
            Body.Note((store.Success == 0 ? "" : "Успешная проверка · " + success + "\n") + (store.Busy ? "Проверяем выпуск…" : store.Result), Theme.Hint, 13);
            var automatic = Body.Check("Проверять раз в сутки", store.Auto);
            automatic.Click += (sender, args) =>
            {
                try
                { store.Configure(automatic.Checked); }
                catch (Exception) { automatic.Checked = store.Auto; Prompt.Tell(this, "Каталог", "Не удалось записать настройку."); }
            };
            var actions = new List<Control> { Body.Button("Сравнить наборы", () => Compare(index), Surface.Main),
                Body.Button("Импорт JSON", Import) };
            if (store.CanRollback || saved.PreviousCatalog != null)
                actions.Add(Body.Button("Откатить…", Rollback));
            Body.Row(actions.ToArray());
            Search(index);
        }

        /// <summary>
        /// Ищет по названиям и отображает полный состав только при открытии строки.
        /// </summary>
        /// <param name="index">Индекс показанного выпуска.</param>
        void Search(CatalogDirectory index)
        {
            var catalog = ServiceCatalog.Read(saved.Catalog);
            var options = index.Choices(catalog).ToArray();
            var list = new ListBox
            {
                BorderStyle = BorderStyle.None,
                BackColor = Theme.Box,
                ForeColor = Theme.Text,
                Font = Theme.Font(Body.Px(15)),
                IntegralHeight = false,
                AccessibleName = "Сервисы и категории",
                DrawMode = DrawMode.OwnerDrawFixed,
                ItemHeight = Body.Px(30)
            };
            Theme.DarkScroll(list);
            list.DrawItem += (sender, args) =>
            {
                if (args.Index < 0 || args.Index >= list.Items.Count)
                    return;
                bool selected = (args.State & DrawItemState.Selected) != 0;
                using (var fill = new SolidBrush(selected ? Theme.Raised : Theme.Box))
                    args.Graphics.FillRectangle(fill, args.Bounds);
                var text = Rectangle.Inflate(args.Bounds, -Body.Px(10), 0);
                Theme.Write(args.Graphics, list.GetItemText(list.Items[args.Index]), text,
                    selected ? Theme.Mint : Theme.Text, Body.Px(14));
            };
            string[] keys = null;
            void Open()
            {
                if (list.SelectedIndex >= 0)
                    Details(this, index.Describe(keys[list.SelectedIndex], catalog));
            }
            var input = Body.Search("Поиск по " + options.Length + " наборам", Body.Button("Состав", Open, Surface.Link));
            Body.Append(list, 185);
            list.DoubleClick += (sender, args) => Open();
            void Filter()
            {
                var query = input.Text.Trim();
                var results = options.Where(pair => pair.Value.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0).ToArray();
                keys = results.Select(pair => pair.Key).ToArray();
                list.BeginUpdate();
                list.Items.Clear();
                list.Items.AddRange(results.Select(pair => pair.Value).ToArray());
                if (keys.Length > 0)
                    list.SelectedIndex = 0;
                list.EndUpdate();
            }
            input.TextChanged += (sender, args) => Filter();
            Filter();
            Body.Note("Выберите наборы в редакторе группы. Полное покрытие сервисов не гарантировано.", Theme.Hint, 13);
        }

        /// <summary>
        /// Не блокирует окно на время запроса к GitHub.
        /// </summary>
        async void CheckNow()
        {
            if (store.Busy)
            { Render(); return; }
            Text = "Каталог · проверяем выпуск…";
            bool checkedNow;
            try
            { checkedNow = await Task.Run(() => store.Check(DateTimeOffset.UtcNow.ToUnixTimeSeconds(), true)); }
            catch (Exception)
            {
                if (!IsDisposed)
                    Prompt.Tell(this, "Каталог", "Не удалось открыть каталог. Правила сохранены.");
                return;
            }
            if (IsDisposed)
                return;
            Text = "Каталог сервисов";
            Render();
            if (!checkedNow)
                Prompt.Tell(this, "Проверка", "Повторите через 30 секунд.");
        }

        /// <summary>
        /// Объясняет несовместимости до общего просмотра фактических изменений.
        /// </summary>
        /// <param name="index">Рассматриваемый выпуск.</param>
        void Compare(CatalogDirectory index)
        {
            var update = index.Propose(saved);
            if (!update.HasComplete && !update.HasPartial)
            {
                Details(this, "Нет изменений для применения.\n" + string.Join("\n", update.Notes));
                return;
            }

            string action = !update.HasPartial ? "Сравнить" :
                update.HasComplete ? "Только полные наборы" : "Сравнить частичное покрытие";
            using (var review = new EditorWindow("Назначения · " + index.Release.Tag, action, 514, 630))
            {
                var body = review.Body;
                body.Note("Текущие правила сохранятся до подтверждения. Закройте окно, чтобы отложить.");
                if (update.HasPartial)
                    body.Note("Частичные наборы включают только поддерживаемые адреса. Выражения regexp и keyword не действуют.", Theme.Amber);
                if (update.Notes.Count > 0)
                    ListChanges(body, string.Join("\n", update.Notes), 112);
                if (update.HasPartial && update.HasComplete)
                    body.Row(body.Button("Сравнить также частичные наборы", () => review.DialogResult = DialogResult.Yes));
                body.Row(body.Button("Отклонить этот выпуск", () =>
                {
                    store.Configure(dismiss: index.Release.Tag);
                    review.Close();
                }, Surface.Link));
                var choice = review.ShowDialog(this);
                if (choice == DialogResult.OK || choice == DialogResult.Yes)
                    Replace(update.Build(includePartial: !update.HasComplete || choice == DialogResult.Yes));
            }
        }

        /// <summary>
        /// Отделяет восстановление поиска от восстановления маршрутов.
        /// </summary>
        void Rollback()
        {
            using (var dialog = new EditorWindow("Откат каталога", "Закрыть", 405))
            {
                dialog.Body.Note("Профили, закрепления, исключения и учтённый трафик не изменятся.");
                if (saved.PreviousCatalog != null)
                    dialog.Body.Row(dialog.Body.Button("Сравнить с прежними назначениями", () =>
                    {
                        dialog.Close();
                        Replace(ServiceCatalog.Read(saved.Catalog).Merge(ServiceCatalog.Read(saved.PreviousCatalog)), true);
                    }));
                if (store.CanRollback)
                    dialog.Body.Row(dialog.Body.Button("Вернуть предыдущий выпуск поиска", () =>
                    {
                        store.Rollback();
                        dialog.Close();
                        Render();
                    }));
                dialog.ShowDialog(this);
            }
        }

        /// <summary>
        /// Поддерживает прежний локальный формат без загрузки данных на сервер.
        /// </summary>
        void Import()
        {
            using (var picker = new OpenFileDialog { Filter = "Каталог JSON|*.json", CheckFileExists = true })
            {
                if (picker.ShowDialog(this) != DialogResult.OK)
                    return;
                if (new FileInfo(picker.FileName).Length > ServiceCatalog.MaxBytes)
                    throw new DisplayError("Файл каталога превышает 1 МиБ.");
                var text = File.ReadAllText(picker.FileName, new UTF8Encoding(false, true));
                var proposed = ServiceCatalog.Read(text);
                var catalog = ServiceCatalog.Read(saved.Catalog);
                Replace(catalog.Import(proposed));
            }
        }

        /// <summary>
        /// Передаёт полный черновик в штатную проверку ядра.
        /// </summary>
        /// <param name="catalog">Выбранный состав.</param>
        /// <param name="rollback">Отказ от повторного предложения этой версии.</param>
        void Replace(string catalog, bool rollback = false)
        {
            if (saved.Revision != UserSettings.Load().Revision)
            {
                DialogResult = DialogResult.Retry;
                return;
            }
            var next = saved.Copy();
            next.PreviousCatalog = rollback ? null : saved.Catalog;
            next.Catalog = catalog;
            if (!apply(next))
                return;
            if (rollback)
            {
                try
                { store.Configure(dismiss: store.Directory.Release.Tag); }
                catch (Exception) { Prompt.Tell(this, "Откат выполнен", "Не удалось скрыть предложение обновления."); }
            }
            Close();
        }

        /// <summary>
        /// Читаемый просмотр длинного списка без ограничения высоты формы.
        /// </summary>
        /// <param name="owner">Окно редактора.</param>
        /// <param name="text">Полный состав набора.</param>
        /// <param name="title">Заголовок состава или списка изменений.</param>
        public static void Details(Form owner, string text, string title = "Состав набора")
        {
            using (var dialog = new EditorWindow(title, "Закрыть", 615, 640))
            {
                ListChanges(dialog.Body, text, 420);
                dialog.ShowDialog(owner);
            }
        }

        /// <summary>
        /// Обеспечивает прокрутку и копирование длинных различий.
        /// </summary>
        /// <param name="body">Контейнер окна.</param>
        /// <param name="text">Полный текст.</param>
        /// <param name="height">Высота в единицах интерфейса.</param>
        public static void ListChanges(PageColumn body, string text, int height)
        {
            body.Append(new TextBox
            {
                ReadOnly = true,
                Multiline = true,
                ScrollBars = ScrollBars.Vertical,
                WordWrap = true,
                BorderStyle = BorderStyle.None,
                MaxLength = 0,
                BackColor = Theme.Box,
                ForeColor = Theme.Text,
                Font = Theme.Font(body.Px(14)),
                Text = text.Replace("\r\n", "\n").Replace("\n", Environment.NewLine)
            }, height);
        }
    }
}
