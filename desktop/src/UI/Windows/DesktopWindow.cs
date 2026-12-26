// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Drawing;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <summary>
    /// Основа главного окна с поддержкой трея и полного экрана.
    /// </summary>
    internal class DesktopWindow : AppWindow
    {
        /// <summary>
        /// Режим отображения окна.
        /// </summary>
        enum DisplayMode
        {
            /// <summary>
            /// Обычное окно.
            /// </summary>
            Normal,
            /// <summary>
            /// Окно в пределах рабочей области.
            /// </summary>
            Maximized,
            /// <summary>
            /// Полный экран текущего монитора.
            /// </summary>
            Full
        }

        /// <summary>
        /// Активный режим окна.
        /// </summary>
        DisplayMode mode;

        /// <summary>
        /// Режим перед переходом на полный экран.
        /// </summary>
        DisplayMode previous;

        /// <summary>
        /// Положение и размер обычного окна.
        /// </summary>
        Rectangle normalBounds;

        /// <summary>
        /// Кнопка сворачивания в трей.
        /// </summary>
        readonly AppButton minimize;

        /// <summary>
        /// Кнопка разворачивания и восстановления окна.
        /// </summary>
        readonly AppButton maximize;

        /// <summary>
        /// Кнопка полноэкранного режима.
        /// </summary>
        readonly AppButton fullScreen;

        /// <summary>
        /// Кнопка скрытия окна.
        /// </summary>
        readonly AppButton close;

        /// <summary>
        /// Высота заголовка в единицах макета.
        /// </summary>
        protected int TitleHeight
        {
            get
            {
                return Math.Min(72, Math.Max(54, (int)(ClientSize.Height / scale * .096f)));
            }
        }

        /// <summary>
        /// Высота доступной для перетаскивания области.
        /// </summary>
        protected override int DragHeight
        {
            get
            {
                return mode == DisplayMode.Normal ? TitleHeight : 0;
            }
        }

        /// <summary>
        /// Левая граница блока системных кнопок.
        /// </summary>
        protected int WindowButtonLeft
        {
            get
            {
                return fullScreen.Left;
            }
        }

        /// <summary>
        /// Создать окно с собственными кнопками управления.
        /// </summary>
        /// <param name="uiScale">Коэффициент масштаба или ноль для автоматического выбора по экрану.</param>
        protected DesktopWindow(float uiScale) : base(1100, 796, uiScale > 0 ? uiScale : Theme.Scale(664, 560))
        {
            var area = Screen.PrimaryScreen.WorkingArea;
            MinimumSize = new Size(Px(664), Px(560));
            ClientSize = new Size(Math.Min(Px(1100), area.Width - 16), Math.Min(Px(796), area.Height - 16));
            minimize = ButtonAt("", 0, 0, 40, 38, Hide, Surface.Bare, Glyph.Minimize);
            maximize = ButtonAt("", 0, 0, 40, 38, ToggleMaximize, Surface.Bare, Glyph.Maximize);
            fullScreen = ButtonAt("", 0, 0, 40, 38, ToggleFull, Surface.Bare, Glyph.Expand);
            close = ButtonAt("", 0, 0, 40, 38, Hide, Surface.Close, Glyph.Close);
            fullScreen.TabIndex = 21;
            minimize.TabIndex = 22;
            maximize.TabIndex = 23;
            close.TabIndex = 24;
            minimize.AccessibleName = "Свернуть в трей";
            close.AccessibleName = "Закрыть в трей";
            UpdateGlyphs();
            Resize += (sender, args) => { if (WindowState == FormWindowState.Minimized) Hide(); };
        }

        /// <summary>
        /// Назначить элементу доступное имя.
        /// </summary>
        /// <param name="control">Элемент интерфейса.</param>
        /// <param name="label">Описание действия.</param>
        protected virtual void Hint(Control control, string label)
        {
            control.AccessibleName = label;
        }

        /// <summary>
        /// Обновить подсказки кнопок окна.
        /// </summary>
        protected void WindowHints()
        {
            Hint(minimize, minimize.AccessibleName);
            Hint(close, close.AccessibleName);
            Hint(maximize, maximize.AccessibleName);
            Hint(fullScreen, fullScreen.AccessibleName);
        }

        /// <summary>
        /// Согласовать значки кнопок с режимом окна.
        /// </summary>
        void UpdateGlyphs()
        {
            bool wide = mode == DisplayMode.Maximized, full = mode == DisplayMode.Full;
            maximize.IconGlyph = wide ? Glyph.Restore : Glyph.Maximize;
            maximize.AccessibleName = wide ? "Вернуть размер окна" : "Развернуть";
            fullScreen.IconGlyph = full ? Glyph.Collapse : Glyph.Expand;
            fullScreen.AccessibleName = full ? "Выйти из полноэкранного режима (Esc)" : "На весь экран (F11)";
        }

        /// <summary>
        /// Разместить системные кнопки в заголовке.
        /// </summary>
        /// <param name="eventArgs">Сведения об изменении компоновки.</param>
        protected override void OnLayout(LayoutEventArgs eventArgs)
        {
            base.OnLayout(eventArgs);
            if (close == null)
                return;
            int end = ClientSize.Width - Px(16), buttonTop = (Px(TitleHeight) - Px(38)) / 2;
            int width = ClientSize.Width < Px(608) ? 31 : 40;
            int step = width + 2;
            close.SetBounds(end - Px(width), buttonTop, Px(width), Px(38));
            maximize.SetBounds(end - Px(step + width), buttonTop, Px(width), Px(38));
            minimize.SetBounds(end - Px(2 * step + width), buttonTop, Px(width), Px(38));
            fullScreen.SetBounds(end - Px(3 * step + width + 16), buttonTop, Px(width), Px(38));
        }

        /// <summary>
        /// Вернуть окно в видимую область монитора.
        /// </summary>
        protected void RestoreFromTray()
        {
            if (WindowState == FormWindowState.Minimized)
                WindowState = FormWindowState.Normal;
            if (mode != DisplayMode.Normal)
                SizeToMonitor();
            else
                Bounds = VisibleBounds(Bounds);
        }

        /// <summary>
        /// Ограничить размеры и положение рабочей областью.
        /// </summary>
        /// <param name="target">Желаемые границы.</param>
        /// <returns>Скорректированные границы окна.</returns>
        Rectangle VisibleBounds(Rectangle target)
        {
            var area = Screen.FromRectangle(target).WorkingArea;
            target.Width = Math.Min(target.Width, area.Width);
            target.Height = Math.Min(target.Height, area.Height);
            target.X = Math.Min(area.Right - target.Width, Math.Max(area.Left, target.X));
            target.Y = Math.Min(area.Bottom - target.Height, Math.Max(area.Top, target.Y));
            return target;
        }

        /// <summary>
        /// Подогнать развёрнутое окно к монитору.
        /// </summary>
        void SizeToMonitor()
        {
            var screen = Screen.FromControl(this);
            Bounds = mode == DisplayMode.Full ? screen.Bounds : screen.WorkingArea;
        }

        /// <summary>
        /// Изменить режим с сохранением прежних границ.
        /// </summary>
        /// <param name="next">Новый режим окна.</param>
        void SetMode(DisplayMode next)
        {
            if (mode == next)
                return;
            if (mode == DisplayMode.Normal)
                normalBounds = Bounds;
            mode = next;
            if (mode == DisplayMode.Normal)
                Bounds = VisibleBounds(normalBounds);
            else
                SizeToMonitor();
            UpdateGlyphs();
            WindowHints();
            Invalidate(true);
        }

        /// <summary>
        /// Переключить обычный и развёрнутый режимы.
        /// </summary>
        void ToggleMaximize()
        {
            SetMode(mode == DisplayMode.Maximized ? DisplayMode.Normal : DisplayMode.Maximized);
        }

        /// <summary>
        /// Перейти на полный экран или вернуть прежний режим.
        /// </summary>
        void ToggleFull()
        {
            if (mode == DisplayMode.Full)
                SetMode(previous);
            else
            {
                previous = mode;
                SetMode(DisplayMode.Full);
            }
        }

        /// <summary>
        /// Обработать F11 и выход по Escape.
        /// </summary>
        /// <param name="msg">Сообщение клавиатуры.</param>
        /// <param name="keys">Нажатые клавиши.</param>
        /// <returns>Истина для обработанной команды.</returns>
        protected override bool ProcessCmdKey(ref Message msg, Keys keys)
        {
            if (keys == Keys.F11 || (keys == Keys.Escape && mode == DisplayMode.Full))
            {
                ToggleFull();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keys);
        }

        /// <summary>
        /// Вернуть размер окна при двойном щелчке по заголовку.
        /// </summary>
        /// <param name="eventArgs">Координаты указателя и состояние кнопок.</param>
        protected override void OnMouseDoubleClick(MouseEventArgs eventArgs)
        {
            if (eventArgs.Button == MouseButtons.Left && eventArgs.Y < Px(TitleHeight) && mode != DisplayMode.Normal)
            {
                if (mode == DisplayMode.Full)
                    ToggleFull();
                else
                    ToggleMaximize();
                return;
            }
            base.OnMouseDoubleClick(eventArgs);
        }

        /// <summary>
        /// Обработать смену монитора и определение границ для растягивания окна.
        /// </summary>
        /// <param name="message">Сообщение Windows.</param>
        protected override void WndProc(ref Message message)
        {
            const int WM_NCHITTEST = 0x84, WM_NCLBUTTONDBLCLK = 0xA3, WM_DISPLAYCHANGE = 0x7e;
            if (message.Msg == WM_NCLBUTTONDBLCLK && message.WParam == (IntPtr)2 && maximize != null)
            {
                ToggleMaximize();
                message.Result = IntPtr.Zero;
                return;
            }
            base.WndProc(ref message);
            if (close == null)
                return;
            if (message.Msg == WM_DISPLAYCHANGE && WindowState == FormWindowState.Normal)
            {
                if (mode == DisplayMode.Normal)
                    Bounds = VisibleBounds(Bounds);
                else
                    SizeToMonitor();
            }
            if (message.Msg != WM_NCHITTEST || mode != DisplayMode.Normal)
                return;
            HitTestBorder(ref message);
        }

        /// <summary>
        /// Определить сторону окна для изменения размера мышью.
        /// </summary>
        /// <param name="message">Сообщение Windows с координатами указателя и кодом области.</param>
        void HitTestBorder(ref Message message)
        {
            var point = PointToClient(new Point(unchecked((int)message.LParam.ToInt64())));
            if (!ClientRectangle.Contains(point))
                return;
            int margin = Px(7);
            bool left = point.X < margin, right = point.X >= Width - margin;
            bool top = point.Y < margin, bottom = point.Y >= Height - margin;
            // Коды границ окна Windows от HTLEFT до HTBOTTOMRIGHT.
            if (top)
                message.Result = (IntPtr)(left ? 13 : right ? 14 : 12);
            else if (bottom)
                message.Result = (IntPtr)(left ? 16 : right ? 17 : 15);
            else if (left || right)
                message.Result = (IntPtr)(left ? 10 : 11);
        }

        /// <summary>
        /// Нарисовать разделитель системных кнопок.
        /// </summary>
        /// <param name="eventArgs">Контекст и область перерисовки.</param>
        protected override void OnPaint(PaintEventArgs eventArgs)
        {
            base.OnPaint(eventArgs);
            int rightEdge = minimize.Left - Px(9), centerY = Px(TitleHeight / 2f);
            Theme.Line(eventArgs.Graphics, Theme.Stroke, rightEdge, centerY - Px(10), rightEdge, centerY + Px(10), Math.Max(1f, scale));
        }
    }
}
