// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Drawing;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <summary>
    /// Временное предупреждение в трее без захвата фокуса.
    /// </summary>
    internal sealed class TrayNotice : AppWindow
    {
        /// <summary>
        /// Таймер автоматического закрытия.
        /// </summary>
        readonly Timer timer = new Timer { Interval = 9000 };

        /// <summary>
        /// Заголовок уведомления.
        /// </summary>
        readonly string heading;

        /// <summary>
        /// Пояснение к состоянию соединения.
        /// </summary>
        readonly string body;

        /// <summary>
        /// Высота зоны перетаскивания.
        /// </summary>
        protected override int DragHeight
        {
            get
            {
                return 0;
            }
        }

        /// <summary>
        /// Признак показа без активации.
        /// </summary>
        protected override bool ShowWithoutActivation
        {
            get
            {
                return true;
            }
        }

        /// <summary>
        /// Параметры окна уведомления Windows.
        /// </summary>
        protected override CreateParams CreateParams
        {
            get
            {
                var p = base.CreateParams;
                p.ExStyle |= 0x08000000 | 0x80;
                return p;
            }
        }

        /// <summary>
        /// Показать уведомление со ссылкой на главное окно.
        /// </summary>
        /// <param name="title">Заголовок.</param>
        /// <param name="text">Пояснение.</param>
        /// <param name="open">Команда открытия клиента.</param>
        public TrayNotice(string title, string text, Action open)
            : base(398, 156, Theme.Scale(600, 600))
        {
            heading = title;
            body = text;
            AccessibleName = title;
            AccessibleDescription = text;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            Cursor = Cursors.Hand;
            var area = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(area.Right - Width - Px(16), area.Bottom - Height - Px(16));
            var close = ButtonAt("", 350, 9, 34, 34, Close, Surface.Close, Glyph.Close);
            close.AccessibleName = "Закрыть уведомление";
            Click += (s, e) =>
            {
                Close();
                open();
            };
            timer.Tick += (s, e) => Close();
            timer.Start();
        }

        /// <summary>
        /// Нарисовать предупреждение.
        /// </summary>
        /// <param name="e">Контекст и область перерисовки.</param>
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            Theme.Symbol(g, Glyph.Logo, Px(31), Px(27), Px(22), Theme.Text);
            Theme.Write(g, Program.Title, Area(52, 12, 268, 30), Theme.Soft, 13 * scale, true);
            Theme.Write(g, heading, Area(20, 46, 360, 30), Theme.Amber, 18 * scale, true);
            Theme.Write(g, body, Area(20, 82, 360, 64), Theme.Soft, 14 * scale, false, Theme.Wrap);
        }

        /// <summary>
        /// Освободить таймер уведомления.
        /// </summary>
        /// <param name="disposing">Истина при явном освобождении управляемых ресурсов.</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing && timer != null)
                timer.Dispose();
            base.Dispose(disposing);
        }
    }
}
