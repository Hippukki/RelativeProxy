// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Drawing;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <summary>
    /// Строка назначения с независимыми колонками для группы, выхода, задержки и объёма.
    /// </summary>
    internal sealed class OverviewCard : CardButton
    {
        /// <summary>
        /// Символ сервиса или типа выхода.
        /// </summary>
        Glyph icon;

        /// <summary>
        /// Название группы.
        /// </summary>
        string heading;

        /// <summary>
        /// Сервисы или приложения, для которых срабатывает правило.
        /// </summary>
        string hint;

        /// <summary>
        /// Страна подтверждённого выхода либо состояние правила.
        /// </summary>
        string status;

        /// <summary>
        /// Имя профиля или причина остановки.
        /// </summary>
        string detail;

        /// <summary>
        /// Код страны для флага. Прямой маршрут помечается глобусом.
        /// </summary>
        string country;

        /// <summary>
        /// Результат проверки с единицей измерения.
        /// </summary>
        string latency;

        /// <summary>
        /// Расход группы за день или краткая характеристика правила.
        /// </summary>
        string amount;

        /// <summary>
        /// Реальный выход при просмотре сохранённых правил, отдельно от настроенного.
        /// </summary>
        string live;

        /// <summary>
        /// Цвет значка назначения.
        /// </summary>
        Color accent;

        /// <summary>
        /// Выделять остановленный маршрут текстом и цветом.
        /// </summary>
        bool warning;

        /// <summary>
        /// Переход к изменению вместо открытия подробностей.
        /// </summary>
        readonly bool editing;

        /// <summary>
        /// Высота обычной строки в доступном пространстве без изменения размера шрифта.
        /// </summary>
        int rowHeight = 73;

        /// <summary>
        /// Подобрать высоту под доступное окно, сохраняя перенос колонок на узких экранах.
        /// </summary>
        /// <param name="units">Высота горизонтальной строки при масштабе 100%.</param>
        public void FitRow(int units)
        {
            if (rowHeight == units)
                return;
            rowHeight = units;
            if (Margin.Bottom > 0)
                Margin = new Padding(0, 0, 0, Px(units < 73 ? 9 : 18));
            FitHeight();
        }

        /// <summary>
        /// Подготовить строку внутри общего списка.
        /// </summary>
        /// <param name="scale">Масштаб интерфейса.</param>
        /// <param name="click">Действие при нажатии или нажатии Enter.</param>
        /// <param name="first">Первая строка.</param>
        /// <param name="last">Последняя строка.</param>
        /// <param name="editing">Показывать признаки редактирования правила.</param>
        public OverviewCard(float scale, Action click, bool first, bool last, bool editing = false)
            : base(scale, click, first, last)
        {
            this.editing = editing;
        }

        /// <summary>
        /// Заменить значения без пересоздания кнопки и потери фокуса.
        /// </summary>
        /// <param name="glyph">Значок назначения.</param>
        /// <param name="title">Группа.</param>
        /// <param name="subtitle">Состав группы.</param>
        /// <param name="state">Заголовок выхода.</param>
        /// <param name="value">Подпись профиля.</param>
        /// <param name="color">Цвет значка.</param>
        /// <param name="code">Код страны.</param>
        /// <param name="delay">Задержка с единицами или прочерк.</param>
        /// <param name="usage">Расход за день либо число правил.</param>
        /// <param name="failed">Признак остановки.</param>
        public void Set(Glyph glyph, string title, string subtitle, string state, string value,
            Color color, string code, string delay, string usage, bool failed)
        {
            if (heading == title && hint == subtitle && status == state && detail == value && icon == glyph &&
                accent == color && country == code && latency == delay && amount == usage && warning == failed)
                return;
            icon = glyph;
            heading = title;
            hint = subtitle;
            status = state;
            detail = value;
            country = code;
            accent = color;
            latency = delay;
            amount = usage;
            warning = failed;
            AccessibleName = title + " · " + state + " · " + value;
            AccessibleDescription = subtitle + " · " + delay + " · " + usage;
            FitHeight();
            Invalidate();
        }

        /// <summary>
        /// Обновить высоту при переходе между горизонтальным и двухрядным представлением.
        /// </summary>
        void FitHeight()
        {
            if (scale <= 0 || heading == null)
                return;
            int height = Width < Px(440) ? 124 : Width < Px(635) && (!editing || live != null) ? 91 : rowHeight;
            if (Height != Px(height))
                Height = Px(height);
        }

        /// <summary>
        /// Проверить доступную ширину после масштабирования.
        /// </summary>
        /// <param name="args">Событие изменения размера.</param>
        protected override void OnResize(EventArgs args)
        {
            base.OnResize(args);
            FitHeight();
            if (HasChildren)
                Controls[0].SetBounds(Width - Px(51), (Height - Px(40)) / 2, Px(40), Px(40));
        }

        /// <summary>
        /// Дать доступ к командам строки по кнопке, правой клавише мыши и Shift+F10.
        /// </summary>
        /// <param name="menu">Контекстные команды.</param>
        public void AttachMenu(ActionMenu menu)
        {
            ContextMenuStrip = menu;
            var button = new AppButton(scale, "", Surface.Bare, Glyph.More)
            {
                AccessibleName = "Действия · " + heading, BackColor = Theme.Box
            };
            button.Click += (sender, args) => menu.OpenBelow(button);
            button.SetBounds(Width - Px(51), (Height - Px(40)) / 2, Px(40), Px(40));
            Controls.Add(button);
        }

        /// <summary>
        /// Обновить лишь текущее направление без перестроения списка правил.
        /// </summary>
        /// <param name="output">Имя работающего выхода или отсутствие сеанса.</param>
        public void SetCurrent(string output)
        {
            if (live == output)
                return;
            live = output;
            AccessibleDescription = hint + " · " + amount + (live == null ? "" : " · Сейчас · " + live);
            FitHeight();
            Invalidate();
        }

        /// <summary>
        /// Показать назначение с отдельным заголовком страны.
        /// </summary>
        /// <param name="graphics">Холст строки.</param>
        protected override void DrawContent(Graphics graphics)
        {
            if (heading == null || Width < Px(200))
                return;
            bool stacked = Width < Px(440);
            bool compact = Width < Px(635);
            int center = stacked ? Px(28) : compact && (!editing || live != null) ? Px(32) : Height / 2;
            int left = Px(compact ? 12 : 19);
            int tile = Px(compact || rowHeight < 62 ? 34 : 40);
            int label = left + tile + Px(compact ? 10 : 14);
            int right = Width - Px(editing ? 54 : 40);
            int end = compact ? right : right - Px(editing ? 146 : 199);
            int split = stacked ? label : label + (end - label) * 46 / 100;
            Tile(graphics, icon, accent, left, tile, center);
            Pair(graphics, heading, hint, label, stacked ? right : split - Px(9), center, Theme.Text);
            if (!stacked)
                Theme.Symbol(graphics, Glyph.Right, split, center, Px(16), Theme.Hint);
            int destination = stacked ? left : split + Px(compact ? 12 : 24);
            int middle = stacked ? Px(76) : center;
            int start = DrawMarker(graphics, destination, middle);
            Pair(graphics, status, detail, start, end - Px(4), middle, warning ? accent : Theme.Text, 16);
            if (!editing || !HasChildren)
                Theme.Symbol(graphics, Glyph.Chevron, Width - Px(20), Height / 2f, Px(15), Theme.Hint);
            DrawMetrics(graphics, compact, right, end, label);
        }

        /// <summary>
        /// Выбрать флаг, глобус либо предупреждение рядом с выходом.
        /// </summary>
        /// <param name="graphics">Холст строки.</param>
        /// <param name="left">Положение значка.</param>
        /// <param name="middle">Середина текста.</param>
        /// <returns>Левый край названия выхода в пикселях.</returns>
        int DrawMarker(Graphics graphics, int left, int middle)
        {
            if (country != null)
                ConnectionStrip.PaintFlag(graphics, new Rectangle(left, middle - Px(8), Px(25), Px(17)), country);
            else
                Theme.Symbol(graphics, warning ? Glyph.Warn : icon == Glyph.Globe || icon == Glyph.Apps ? Glyph.Globe : Glyph.Routes,
                    left + Px(12), middle, Px(21), accent);
            return left + Px(35);
        }

        /// <summary>
        /// Разнести показатели по колонкам либо подписям нижнего ряда.
        /// </summary>
        /// <param name="graphics">Холст строки.</param>
        /// <param name="compact">Сокращённый вид.</param>
        /// <param name="right">Правый край текста.</param>
        /// <param name="end">Конец колонки назначения.</param>
        /// <param name="label">Начало текста группы.</param>
        void DrawMetrics(Graphics graphics, bool compact, int right, int end, int label)
        {
            if (live != null)
            {
                if (compact)
                {
                    var line = new Rectangle(label, Height - Px(27), right - label, Px(22));
                    Theme.Write(graphics, "Сейчас · " + live, line, Theme.Soft, Px(13));
                }
                else
                {
                    Pair(graphics, live, "Сейчас", end + Px(12), right, Height / 2, Theme.Text, 14);
                }
                return;
            }
            if (editing && compact)
                return;
            int middle = compact ? Height - Px(16) : Height / 2;
            if (!editing)
            {
                int left = compact ? label : end + Px(5);
                bool measured = latency != "—";
                if (measured)
                    Theme.Symbol(graphics, Glyph.Signal, left + Px(8), middle, Px(15), Theme.Mint);
                var time = new Rectangle(left + Px(measured ? 21 : 0), middle - Px(11), Px(76), Px(22));
                Theme.Write(graphics, latency, time, measured ? Theme.Text : Theme.Hint, Px(13));
            }
            var value = new Rectangle(right - Px(103), middle - Px(12), Px(103), Px(24));
            Theme.Write(graphics, amount, value, editing || amount == "—" ? Theme.Soft : Theme.Text,
                Px(editing ? 13 : 14), false, Theme.Row | TextFormatFlags.Right);
        }
    }
}
