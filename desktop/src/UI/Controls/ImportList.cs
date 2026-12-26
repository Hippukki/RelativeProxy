// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <summary>
    /// Предпросмотр результатов импорта. Пропущенные записи остаются в списке с причиной.
    /// </summary>
    internal sealed class ImportList : ListBox
    {
        /// <summary>
        /// Проверенные серверы в порядке источника.
        /// </summary>
        readonly IReadOnlyList<ImportItem> servers;

        /// <summary>
        /// Масштаб окна.
        /// </summary>
        readonly float factor;

        /// <summary>
        /// Подготовить строки подписки с полными подписями для клавиатурного просмотра.
        /// </summary>
        /// <param name="factor">Масштаб окна.</param>
        /// <param name="servers">Элементы полученной подписки.</param>
        public ImportList(float factor, IReadOnlyList<ImportItem> servers)
        {
            this.factor = factor;
            this.servers = servers;
            DrawMode = DrawMode.OwnerDrawFixed;
            ItemHeight = Px(62);
            BorderStyle = BorderStyle.None;
            IntegralHeight = false;
            BackColor = Theme.Ink;
            ForeColor = Theme.Text;
            AccessibleName = "Проверенные записи";
            Theme.DarkScroll(this);
            foreach (var server in servers)
                Items.Add(server.Name + " · " + (Countries.Name(server.Country) ?? "Страна неизвестна") +
                    " · " + (server.Reason ?? server.Server?.Description ?? "Не поддерживается"));
        }

        /// <summary>
        /// Преобразовать размер в физические пиксели.
        /// </summary>
        /// <param name="units">Размер при 100%.</param>
        /// <returns>Размер на этом экране.</returns>
        int Px(int units) => (int)System.Math.Round(units * factor);

        /// <summary>
        /// Нарисовать флаг, две строки описания и отдельный результат проверки.
        /// </summary>
        /// <param name="args">Индекс сервера и холст.</param>
        protected override void OnDrawItem(DrawItemEventArgs args)
        {
            if (args.Index < 0 || args.Index >= servers.Count)
                return;
            var server = servers[args.Index];
            var row = args.Bounds;
            var canvas = args.Graphics;
            canvas.SmoothingMode = SmoothingMode.AntiAlias;
            bool available = server.Server != null;
            bool selected = (args.State & DrawItemState.Selected) != 0;
            using (var fill = new SolidBrush(selected ? Theme.Raised : Theme.Ink))
                canvas.FillRectangle(fill, row);
            int center = row.Top + row.Height / 2;
            if (server.Country != null)
                ConnectionStrip.PaintFlag(canvas, new Rectangle(Px(5), center - Px(8), Px(25), Px(17)), server.Country);
            else
                Theme.Symbol(canvas, Glyph.Globe, Px(17), center, Px(20), Theme.Soft);
            string label = Countries.Name(server.Country) ?? server.Name;
            string detail = (label == server.Name ? "" : server.Name + " · ") + (server.Reason ?? server.Server?.Description);
            int width = row.Width - Px(available ? 87 : 153);
            Theme.Write(canvas, label, new Rectangle(Px(44), center - Px(23), width, Px(24)), Theme.Text, Px(15), true);
            Theme.Write(canvas, detail, new Rectangle(Px(44), center + Px(2), width, Px(21)), Theme.Soft, Px(13));
            if (available)
                Theme.Symbol(canvas, Glyph.Done, row.Right - Px(16), center, Px(18), Theme.Mint);
            else
            {
                var tag = new Rectangle(row.Right - Px(102), center - Px(14), Px(97), Px(28));
                Theme.Rect(canvas, tag, Px(7), Theme.Mix(Theme.Ink, Theme.Amber, .16f), Color.Transparent);
                Theme.Write(canvas, "Пропущено", tag, Theme.Amber, Px(12), false, Theme.Row | TextFormatFlags.HorizontalCenter);
            }
            Theme.Line(canvas, Theme.Stroke, row.X, row.Bottom - 1, row.Right, row.Bottom - 1, factor);
            args.DrawFocusRectangle();
        }
    }
}
