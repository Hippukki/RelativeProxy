// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System.Windows.Forms;

namespace RelativeProxy
{
    /// <summary>
    /// Подмена модальных диалогов в тестах WinForms.
    /// </summary>
    internal static class Prompt
    {
        /// <summary>
        /// Ответ на следующий запрос подтверждения.
        /// </summary>
        public static bool Confirm = true;

        /// <summary>
        /// Текст или заголовок последнего диалога.
        /// </summary>
        public static string LastMessage;

        /// <summary>
        /// Запомнить запрос и вернуть заданный ответ.
        /// </summary>
        /// <param name="owner">Родительское окно.</param>
        /// <param name="title">Заголовок.</param>
        /// <param name="text">Текст вопроса.</param>
        /// <param name="action">Подпись подтверждения.</param>
        /// <param name="type">Вид уведомления.</param>
        /// <returns>Значение, заданное тестом.</returns>
        public static bool Ask(Form owner, string title, string text, string action, Notice type = Notice.Caution)
        {
            LastMessage = title;
            return Confirm;
        }

        /// <summary>
        /// Запомнить текст сообщения без открытия окна.
        /// </summary>
        /// <param name="owner">Родительское окно.</param>
        /// <param name="title">Заголовок.</param>
        /// <param name="text">Текст сообщения.</param>
        /// <param name="type">Вид уведомления.</param>
        public static void Tell(Form owner, string title, string text, Notice type)
        {
            LastMessage = text;
        }
    }
}
