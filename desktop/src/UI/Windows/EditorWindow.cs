// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Drawing;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <summary>
    /// Редактор с прокручиваемым содержимым и постоянно доступной кнопкой подтверждения.
    /// </summary>
    internal class EditorWindow : AppWindow
    {
        /// <summary>
        /// Прокручиваемые поля формы.
        /// </summary>
        public readonly PageColumn Body;

        /// <summary>
        /// Основное действие окна, доступное также с клавиатуры.
        /// </summary>
        public readonly AppButton Apply;

        /// <summary>
        /// Условие успешного завершения. При отказе окно остаётся открытым для исправления.
        /// </summary>
        public Func<bool> Submit { get; set; }

        /// <summary>
        /// Подготовить диалог с заголовком и закреплёнными действиями.
        /// </summary>
        /// <param name="title">Заголовок для пользователя.</param>
        /// <param name="action">Подпись основной кнопки.</param>
        /// <param name="height">Высота макета в единицах интерфейса.</param>
        /// <param name="width">Ширина макета в единицах интерфейса.</param>
        public EditorWindow(string title, string action = "Сохранить", int height = 600, int width = 568)
            : base(width, height)
        {
            Text = title;
            StartPosition = FormStartPosition.CenterParent;
            CancelButton = ButtonAt("", width - 58, 12, 38, 38, Close, Surface.Close, Glyph.Close);
            ((AppButton)CancelButton).AccessibleName = "Закрыть";
            Body = Place(new PageColumn(scale), 24, 80, width - 34, height - 167);
            int applyWidth = Math.Min(width - 168, Math.Max(112, 42 + action.Length * 9));
            int applyLeft = width - 24 - applyWidth;
            if (action != "Закрыть" && action != "Понятно")
                ButtonAt("Отмена", applyLeft - 121, height - 60, 110, 42, Close, Surface.Secondary, size: 13);
            Apply = ButtonAt(action, applyLeft, height - 60, applyWidth, 42, Commit, Surface.Main, size: 13);
            AcceptButton = Apply;
        }

        /// <summary>
        /// Выполнить подтверждённое действие и показать только безопасное описание ошибки.
        /// </summary>
        void Commit()
        {
            try
            {
                if (Submit == null || Submit())
                    DialogResult = DialogResult.OK;
            }
            catch (Exception ex)
            {
                Prompt.Tell(this, "Не удалось применить", Session.SafeMessage(ex), Notice.Caution);
            }
        }

        /// <summary>
        /// Нарисовать заголовок редактора.
        /// </summary>
        /// <param name="eventArgs">Параметры события.</param>
        protected override void OnPaint(PaintEventArgs eventArgs)
        {
            base.OnPaint(eventArgs);
            Theme.Line(eventArgs.Graphics, Theme.Stroke, 0, Px(63), Width, Px(63), scale);
            Theme.Line(eventArgs.Graphics, Theme.Stroke, 0, Height - Px(76), Width, Height - Px(76), scale);
            Theme.Write(eventArgs.Graphics, Text, new Rectangle(Px(24), Px(10), Width - Px(92), Px(45)),
                Theme.Text, Px(21), true);
        }
    }
}
