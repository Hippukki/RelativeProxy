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
        /// Сохранённое назначение или последнее измерение выбранного выхода.
        /// </summary>
        RouteLabel target;

        /// <summary>
        /// Название группы.
        /// </summary>
        string heading;

        /// <summary>
        /// Сервисы или приложения, для которых срабатывает правило.
        /// </summary>
        string hint;

        /// <summary>
        /// Расход группы за день или краткая характеристика правила.
        /// </summary>
        string amount;

        /// <summary>
        /// Реальный выход при просмотре сохранённых правил, отдельно от настроенного.
        /// </summary>
        string live;

        /// <summary>
        /// Переход к изменению вместо открытия подробностей.
        /// </summary>
        readonly bool editing;

        /// <summary>
        /// Высота обычной строки в доступном пространстве без изменения размера шрифта.
        /// </summary>
        int rowHeight = 73;

        /// <summary>
        /// Общий маршрут в низком окне занимает две строки вместе с задержкой и расходом.
        /// </summary>
        bool condensed;

        /// <summary>
        /// Подобрать высоту под доступное окно, сохраняя перенос колонок на узких экранах.
        /// </summary>
        /// <param name="units">Высота горизонтальной строки при масштабе 100%.</param>
        /// <param name="shortDefault">Объединить подписи общего маршрута в узком окне.</param>
        public void FitRow(int units, bool shortDefault = false)
        {
            if (rowHeight == units && condensed == shortDefault)
                return;
            rowHeight = units;
            condensed = shortDefault;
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
        /// <param name="title">Группа.</param>
        /// <param name="subtitle">Состав группы.</param>
        /// <param name="output">Сведения о выходе.</param>
        /// <param name="usage">Расход за день либо число правил.</param>
        public void Set(string title, string subtitle, RouteLabel output, string usage)
        {
            if (heading == title && hint == subtitle && amount == usage && output.Matches(target))
                return;
            heading = title;
            hint = subtitle;
            amount = usage;
            target = output;
            AccessibleName = title + " · " + target.Title + " · " + target.Detail;
            RefreshDescription();
            FitHeight();
            Invalidate();
        }

        /// <summary>
        /// Сообщить диктору только актуальные значения, без пустых колонок редактора.
        /// </summary>
        void RefreshDescription()
        {
            var description = hint;
            if (!editing)
                description += " · " + target.Latency;
            if (!string.IsNullOrEmpty(amount))
                description += " · " + amount;
            if (live != null)
                description += " · Сейчас · " + live;
            AccessibleDescription = description;
        }

        /// <summary>
        /// В очень узком окне выход переходит под название группы.
        /// </summary>
        bool Stacked => Width < Px(440);

        /// <summary>
        /// Для всех колонок в одну строку требуется не менее 635 логических пикселей.
        /// </summary>
        bool Compact => Width < Px(635);

        /// <summary>
        /// Под основными данными остаётся строка измерений или работающего выхода.
        /// </summary>
        bool ExtraLine => Compact && (!editing || live != null);

        /// <summary>
        /// Обновить высоту при переходе между горизонтальным и двухрядным представлением.
        /// </summary>
        void FitHeight()
        {
            if (scale <= 0 || heading == null)
                return;
            int height = ExtraLine ? 91 : rowHeight;
            if (Stacked)
                height = 124;
            if (condensed)
                height = rowHeight;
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
                AccessibleName = "Действия · " + heading,
                BackColor = Theme.Box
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
            RefreshDescription();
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
            if (condensed && Compact)
            {
                DrawDefault(graphics);
                return;
            }
            int center = ExtraLine ? Px(32) : Height / 2;
            if (Stacked)
                center = Px(28);
            int left = Px(Compact ? 12 : 19);
            int tile = Px(Compact || rowHeight < 62 ? 34 : 40);
            int label = left + tile + Px(Compact ? 10 : 14);
            int right = Width - Px(editing ? 54 : 40);
            int end = Compact ? right : right - Px(editing ? 146 : 199);
            int split = Stacked ? label : label + (end - label) * 46 / 100;
            Tile(graphics, target.Icon, target.Accent, left, tile, center);
            Pair(graphics, heading, hint, label, Stacked ? right : split - Px(9), center, Theme.Text);
            if (!Stacked)
                Theme.Symbol(graphics, Glyph.Right, split, center, Px(16), Theme.Hint);
            int destination = Stacked ? left : split + Px(Compact ? 12 : 24);
            int middle = Stacked ? Px(76) : center;
            int start = DrawMarker(graphics, destination, middle);
            Pair(graphics, target.Title, target.Detail, start, end - Px(4), middle,
                target.Warning ? target.Accent : Theme.Text, 16);
            if (!editing || !HasChildren)
                Theme.Symbol(graphics, Glyph.Chevron, Width - Px(20), Height / 2f, Px(15), Theme.Hint);
            DrawMetrics(graphics, right, end, label);
        }

        /// <summary>
        /// Сохранить название, выход, задержку и расход без отдельной строки «Без отдельных правил».
        /// </summary>
        /// <param name="graphics">Холст строки.</param>
        void DrawDefault(Graphics graphics)
        {
            int center = Height / 2;
            int edge = Width - Px(35);
            int start = DrawMarker(graphics, Px(14), center);
            Pair(graphics, heading, target.Title + " · " + target.Detail, start, edge - Px(98),
                center, target.Warning ? target.Accent : Theme.Text, 14);
            var area = new Rectangle(edge - Px(94), center - Px(21), Px(94), Px(20));
            var alignment = Theme.Row | TextFormatFlags.Right;
            Theme.Write(graphics, target.Latency, area, target.Milliseconds.HasValue ? Theme.Mint : Theme.Hint,
                Px(13), false, alignment);
            area.Offset(0, Px(21));
            Theme.Write(graphics, amount, area, Theme.Soft, Px(13), false, alignment);
            Theme.Symbol(graphics, Glyph.Chevron, Width - Px(20), center, Px(15), Theme.Hint);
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
            if (target.Country != null)
            {
                var flag = new Rectangle(left, middle - Px(8), Px(25), Px(17));
                ConnectionStrip.PaintFlag(graphics, flag, target.Country);
            }
            else
            {
                bool direct = target.Icon == Glyph.Globe || target.Icon == Glyph.Apps;
                var marker = direct ? Glyph.Globe : Glyph.Routes;
                if (target.Warning)
                    marker = Glyph.Warn;
                Theme.Symbol(graphics, marker, left + Px(12), middle, Px(21), target.Accent);
            }
            return left + Px(35);
        }

        /// <summary>
        /// Разнести показатели по колонкам либо подписям нижнего ряда.
        /// </summary>
        /// <param name="graphics">Холст строки.</param>
        /// <param name="right">Правый край текста.</param>
        /// <param name="end">Конец колонки назначения.</param>
        /// <param name="label">Начало текста группы.</param>
        void DrawMetrics(Graphics graphics, int right, int end, int label)
        {
            if (live != null)
            {
                if (Compact)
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
            if (editing && Compact)
                return;
            int middle = Compact ? Height - Px(16) : Height / 2;
            if (!editing)
            {
                int left = Compact ? label : end + Px(5);
                bool measured = target.Milliseconds.HasValue;
                if (measured)
                    Theme.Symbol(graphics, Glyph.Signal, left + Px(8), middle, Px(15), Theme.Mint);
                var time = new Rectangle(left + Px(measured ? 21 : 0), middle - Px(11), Px(76), Px(22));
                Theme.Write(graphics, target.Latency, time, measured ? Theme.Text : Theme.Hint, Px(13));
            }
            var value = new Rectangle(right - Px(103), middle - Px(12), Px(103), Px(24));
            Theme.Write(graphics, amount, value, editing || amount == "—" ? Theme.Soft : Theme.Text,
                Px(editing ? 13 : 14), false, Theme.Row | TextFormatFlags.Right);
        }
    }
}
