// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <summary>
    /// Поле ввода с подсказкой, значком и режимом скрытия пароля.
    /// </summary>
    internal sealed class ServerField : Panel
    {
        /// <summary>
        /// Масштаб поля.
        /// </summary>
        readonly float scale;

        /// <summary>
        /// Подсказка для пустого поля.
        /// </summary>
        readonly Label cue;

        /// <summary>
        /// Значок назначения поля.
        /// </summary>
        readonly Glyph glyph;

        /// <summary>
        /// Редактор пользовательского значения.
        /// </summary>
        public readonly TextBox Input;

        /// <summary>
        /// Кнопка показа пароля.
        /// </summary>
        public readonly AppButton Eye;

        /// <summary>
        /// Перевести размер макета в пиксели.
        /// </summary>
        /// <param name="n">Размер в единицах макета.</param>
        /// <returns>Размер с учётом масштаба.</returns>
        int Px(float n)
        {
            return (int)Math.Round(n * scale);
        }

        /// <summary>
        /// Создать поле ввода.
        /// </summary>
        /// <param name="s">Масштаб.</param>
        /// <param name="label">Доступное имя поля.</param>
        /// <param name="placeholder">Подсказка при отсутствии текста.</param>
        /// <param name="maxLength">Ограничение длины текста.</param>
        /// <param name="icon">Значок поля.</param>
        /// <param name="width">Ширина поля.</param>
        /// <param name="password">Признак ввода пароля.</param>
        public ServerField(float s, string label, string placeholder, int maxLength, Glyph icon, int width, bool password = false)
        {
            scale = s;
            glyph = icon;
            DoubleBuffered = true;
            ResizeRedraw = true;
            BackColor = Theme.Ink;
            Cursor = Cursors.IBeam;
            Size = new Size(Px(width), Px(44));
            TabStop = false;
            Input = new TextBox
            {
                Font = Theme.Font(15 * s),
                AccessibleName = label,
                BorderStyle = BorderStyle.None,
                MaxLength = maxLength,
                ForeColor = Theme.Text,
                BackColor = Theme.Box,
                UseSystemPasswordChar = password,
                Multiline = false,
                AutoSize = true
            };
            Input.Width = Width - Px(password ? 85 : 55);
            Input.Location = new Point(Px(40), (Height - Input.PreferredHeight) / 2);
            Controls.Add(Input);
            cue = new Label
            {
                Text = placeholder,
                AutoSize = false,
                BackColor = Theme.Box,
                ForeColor = Theme.Hint,
                Font = Theme.Font(14 * s),
                TextAlign = ContentAlignment.MiddleLeft,
                UseMnemonic = false,
                Left = Input.Left - Px(2),
                Top = Px(6),
                Width = Input.Width,
                Height = Height - Px(12),
                TabStop = false
            };
            cue.MouseDown += (o, e) => Input.Focus();
            Controls.Add(cue);
            cue.BringToFront();
            Input.GotFocus += (o, e) => RefreshField();
            Input.LostFocus += (o, e) => RefreshField();
            Input.TextChanged += (o, e) => RefreshField();
            Input.ReadOnlyChanged += (o, e) => RefreshField();
            if (password)
            {
                Eye = new AppButton(scale, "", Surface.Bare, Glyph.Eye)
                {
                    BackColor = Theme.Box,
                    AccessibleName = "Показать пароль",
                    Bounds = new Rectangle(Width - Px(40), Px(6), Px(32), Px(32))
                };
                Eye.Click += (o, e) => Reveal(Input.UseSystemPasswordChar);
                Controls.Add(Eye);
            }
            RefreshField();
            PerformLayout();
        }

        /// <summary>
        /// Расположить редактор и кнопку показа пароля.
        /// </summary>
        /// <param name="e">Сведения об изменении компоновки.</param>
        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (Input == null || cue == null)
                return;
            int left = Px(40), right = Eye != null ? Px(48) : Px(14);
            Input.SetBounds(left, (Height - Input.PreferredHeight) / 2, Math.Max(1, Width - left - right), Input.PreferredHeight);
            cue.SetBounds(left - Px(2), Px(5), Input.Width, Height - Px(10));
            if (Eye != null)
                Eye.SetBounds(Width - Px(41), (Height - Px(32)) / 2, Px(32), Px(32));
        }

        /// <summary>
        /// Переключить видимость символов пароля.
        /// </summary>
        /// <param name="value">Признак показа открытого текста.</param>
        public void Reveal(bool value)
        {
            if (Eye == null)
                return;
            bool show = value && !Input.ReadOnly;
            if (Input.UseSystemPasswordChar == show)
                Input.UseSystemPasswordChar = !show;
            Eye.IconGlyph = show ? Glyph.EyeOff : Glyph.Eye;
            Eye.AccessibleName = show ? "Скрыть пароль" : "Показать пароль";
        }

        /// <summary>
        /// Обновить подсказку и оформление поля.
        /// </summary>
        void RefreshField()
        {
            cue.Visible = Input.TextLength == 0 && !Input.Focused && !Input.ReadOnly;
            Input.ForeColor = Input.ReadOnly ? Theme.Soft : Theme.Text;
            Input.TabStop = !Input.ReadOnly;
            if (Eye != null)
            {
                Eye.Visible = !Input.ReadOnly;
                if (Input.ReadOnly)
                    Reveal(false);
            }
            Invalidate();
        }

        /// <summary>
        /// Передать фокус редактору при нажатии на поле.
        /// </summary>
        /// <param name="e">Координаты указателя и состояние кнопок.</param>
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (!Input.ReadOnly)
                Input.Focus();
            base.OnMouseDown(e);
        }

        /// <summary>
        /// Нарисовать фон, рамку и значок поля.
        /// </summary>
        /// <param name="e">Контекст и область перерисовки.</param>
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(BackColor);
            bool focus = Input.Focused && !Input.ReadOnly;
            Theme.Rect(g, Theme.Frame(Width, Height, 1.5f * scale), 10 * scale, Theme.Box,
                focus ? Theme.Mint : Input.ReadOnly ? Theme.Raised : Theme.Stroke, focus ? 1.5f * scale : scale);
            Theme.Symbol(g, glyph, Px(22), Height * .5f, Px(18), focus ? Theme.Mint : Theme.Hint);
        }
    }
}
