// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <summary>
    /// Единый список серверов с заголовками источников, измерениями и быстрым выбором избранного.
    /// </summary>
    internal sealed class ConnectionList : ListBox
    {
        /// <summary>
        /// Масштаб для заголовков и элементов.
        /// </summary>
        readonly float scale;

        /// <summary>
        /// Название подписки.
        /// </summary>
        readonly Func<ConnectionRecord, string> source;

        /// <summary>
        /// Доступность или задержка выбранного выхода.
        /// </summary>
        readonly Func<ConnectionRecord, string> status;

        /// <summary>
        /// Строка под указателем.
        /// </summary>
        int hovered = -1;

        /// <summary>
        /// Идентификатор профиля, выбранного для запуска.
        /// </summary>
        public string Active { get; set; }

        /// <summary>
        /// Подготовить отрисовку и горячие клавиши действий.
        /// </summary>
        /// <param name="scale">Масштаб интерфейса.</param>
        /// <param name="source">Имя поставщика.</param>
        /// <param name="status">Краткий статус.</param>
        /// <param name="favorite">Действие звезды.</param>
        /// <param name="edit">Действие открытия сведений.</param>
        public ConnectionList(float scale, Func<ConnectionRecord, string> source, Func<ConnectionRecord, string> status,
            Action favorite, Action edit)
        {
            this.scale = scale;
            this.source = source;
            this.status = status;
            IntegralHeight = false;
            DrawMode = DrawMode.OwnerDrawVariable;
            BorderStyle = BorderStyle.None;
            AccessibleName = "Подключения. Enter — сведения. Пробел — избранное.";
            BackColor = Theme.Ink;
            ForeColor = Theme.Text;
            Theme.DarkScroll(this);
            MouseClick += (sender, args) =>
            {
                if (args.Button == MouseButtons.Left && OverStar(args.Location))
                    favorite();
            };
            MouseDoubleClick += (sender, args) =>
            {
                if (SelectedIndex >= 0 && !OverStar(args.Location) && args.Button == MouseButtons.Left)
                    edit();
            };
            KeyDown += (sender, args) =>
            {
                if (SelectedIndex < 0 || args.Modifiers != Keys.None)
                    return;
                if (args.KeyCode == Keys.Space)
                    favorite();
                else if (args.KeyCode == Keys.Enter)
                    edit();
                else
                    return;
                args.SuppressKeyPress = true;
            };
        }

        /// <summary>
        /// Перевести длину в физические пиксели.
        /// </summary>
        /// <param name="units">Размер при масштабе 100%.</param>
        /// <returns>Размер на текущем экране.</returns>
        int Px(int units) => (int)Math.Round(units * scale);

        /// <summary>
        /// Определить начало новой группы.
        /// </summary>
        /// <param name="index">Номер элемента.</param>
        /// <returns>Истина при смене источника.</returns>
        bool First(int index) => index == 0 || ((ConnectionRecord)Items[index]).Source != ((ConnectionRecord)Items[index - 1]).Source;

        /// <summary>
        /// Получить высоту записи вместе с заголовком первого сервера.
        /// </summary>
        /// <param name="index">Индекс элемента.</param>
        /// <returns>Высота в пикселях.</returns>
        int RowHeight(int index) => Px(First(index) ? 108 : 64);

        /// <summary>
        /// Ограничить высоту списка, сохранив системную прокрутку длинной подписки.
        /// </summary>
        public void FitRows()
        {
            int height = 0;
            for (int index = 0; index < Math.Min(Items.Count, 6); index++)
                height += RowHeight(index);
            Height = Math.Max(Px(64), Math.Min(Px(430), height));
        }

        /// <summary>
        /// Передать оконной системе высоту строки.
        /// </summary>
        /// <param name="args">Индекс измеряемого сервера.</param>
        protected override void OnMeasureItem(MeasureItemEventArgs args)
        {
            if (args.Index >= 0 && args.Index < Items.Count)
                args.ItemHeight = RowHeight(args.Index);
        }

        /// <summary>
        /// Отличить нажатие звезды от выбора профиля.
        /// </summary>
        /// <param name="point">Координаты относительно списка.</param>
        /// <returns>Попадание в область звезды конкретного сервера.</returns>
        bool OverStar(Point point)
        {
            int index = IndexFromPoint(point);
            if (index < 0)
                return false;
            var bounds = GetItemRectangle(index);
            return point.X >= bounds.Right - Px(51) && point.Y >= bounds.Bottom - Px(54);
        }

        /// <summary>
        /// Подсветить строку и показать действие звезды.
        /// </summary>
        /// <param name="args">Положение указателя.</param>
        protected override void OnMouseMove(MouseEventArgs args)
        {
            base.OnMouseMove(args);
            Cursor = OverStar(args.Location) ? Cursors.Hand : Cursors.Default;
            int index = IndexFromPoint(args.Location);
            if (index == hovered)
                return;
            hovered = index;
            Invalidate();
        }

        /// <summary>
        /// Снять подсветку после ухода указателя.
        /// </summary>
        /// <param name="args">Событие мыши.</param>
        protected override void OnMouseLeave(EventArgs args)
        {
            base.OnMouseLeave(args);
            hovered = -1;
            Invalidate();
        }

        /// <summary>
        /// Выбирать под указателем также при открытии контекстного меню.
        /// </summary>
        /// <param name="args">Координаты и кнопка.</param>
        protected override void OnMouseDown(MouseEventArgs args)
        {
            base.OnMouseDown(args);
            if (args.Button == MouseButtons.Right)
                SelectedIndex = IndexFromPoint(args.Location);
        }

        /// <summary>
        /// Нарисовать одну видимую запись без создания дочерних окон.
        /// </summary>
        /// <param name="args">Текущий сервер и холст.</param>
        protected override void OnDrawItem(DrawItemEventArgs args)
        {
            if (args.Index < 0 || args.Index >= Items.Count)
                return;
            var record = (ConnectionRecord)Items[args.Index];
            var canvas = args.Graphics;
            var row = args.Bounds;
            bool first = First(args.Index);
            bool last = args.Index == Items.Count - 1 || First(args.Index + 1);
            bool selected = (args.State & DrawItemState.Selected) != 0;
            canvas.SmoothingMode = SmoothingMode.AntiAlias;
            using (var background = new SolidBrush(Theme.Ink))
                canvas.FillRectangle(background, row);
            if (first)
            {
                var title = new Rectangle(row.X, row.Y, row.Width, Px(41));
                Theme.Write(canvas, record.Source == null ? "Свои подключения" : source(record),
                    title, Theme.Text, Px(17), true);
            }
            row = new Rectangle(row.Left, row.Bottom - Px(64), row.Width, Px(64));
            var state = canvas.Save();
            canvas.SetClip(row, CombineMode.Intersect);
            var frame = Theme.Frame(row.Width, row.Height, scale);
            frame.Offset(row.Left, row.Top);
            if (!first)
            {
                frame.Y -= Px(15);
                frame.Height += Px(15);
            }
            if (!last)
                frame.Height += Px(15);
            var fill = selected ? Theme.Selection : args.Index == hovered ? Theme.Raised : Theme.Box;
            Theme.Rect(canvas, frame, Px(14), fill, Theme.Stroke, scale);
            if (!first)
                Theme.Line(canvas, Theme.Stroke, row.Left, row.Top, row.Right, row.Top, scale);
            DrawProfile(canvas, record, row);
            if (selected && Focused && ShowFocusCues)
            {
                row.Inflate(-Px(3), -Px(3));
                Theme.Rect(canvas, row, Px(10), Color.Transparent, Theme.Mint, scale);
            }
            canvas.Restore(state);
        }

        /// <summary>
        /// Разнести название, протокол, задержку и звезду по отдельным колонкам.
        /// </summary>
        /// <param name="canvas">Холст списка.</param>
        /// <param name="record">Текущий профиль.</param>
        /// <param name="row">Область без заголовка.</param>
        void DrawProfile(Graphics canvas, ConnectionRecord record, Rectangle row)
        {
            int middle = row.Top + row.Height / 2;
            int left = row.Left + Px(17);
            bool compact = row.Width < Px(565);
            if (record.Country != null)
                ConnectionStrip.PaintFlag(canvas, new Rectangle(left, middle - Px(8), Px(25), Px(17)), record.Country);
            else
                Theme.Symbol(canvas, record.Server.IsProxy ? Glyph.Server : Glyph.Shield, left + Px(12), middle, Px(21), Theme.Sky);
            int start = left + Px(38);
            int edge = row.Right - Px(52);
            int state = edge - Px(112);
            int split = compact ? state : start + (state - start) / 2;
            string title = record.Name + (Active == record.Id ? "   ·   Выбран" : "");
            string hint = Countries.Name(record.Country) ?? source(record);
            if (compact)
                hint = record.Server.Description + "  ·  " + hint;
            Theme.Write(canvas, title, new Rectangle(start, middle - Px(22), split - start - Px(6), Px(23)),
                Active == record.Id ? Theme.Mint : Theme.Text, Px(15), true);
            Theme.Write(canvas, hint, new Rectangle(start, middle + Px(2), split - start - Px(6), Px(20)), Theme.Soft, Px(13));
            if (!compact)
                Theme.Write(canvas, record.Server.Description, new Rectangle(split, row.Top, state - split, row.Height),
                    Theme.Soft, Px(13));
            string reading = status(record);
            bool tested = reading.EndsWith(" мс", StringComparison.Ordinal);
            if (tested)
            {
                using (var face = Theme.Font(Px(13)))
                {
                    int width = TextRenderer.MeasureText(canvas, reading, face, Size.Empty, Theme.Base | TextFormatFlags.SingleLine).Width;
                    Theme.Symbol(canvas, Glyph.Signal, edge - width - Px(14), middle, Px(16), Theme.Mint);
                }
            }
            var area = new Rectangle(state, row.Top, edge - state, row.Height);
            Theme.Write(canvas, reading, area, tested ? Theme.Text : reading == "Не проверено" ? Theme.Hint : Theme.Amber,
                Px(13), false, Theme.Row | TextFormatFlags.Right);
            Theme.Symbol(canvas, Glyph.Star, row.Right - Px(25), middle, Px(19), record.Favorite ? Theme.Amber : Theme.Hint);
        }
    }
}
