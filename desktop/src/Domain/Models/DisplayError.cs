// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.ComponentModel;

namespace RelativeProxy
{
    /// <summary>
    /// Ошибка с безопасным сообщением для пользователя и кодом для журнала.
    /// </summary>
    internal sealed class DisplayError : Exception
    {
        /// <summary>
        /// Диагностическое событие без текста ошибки.
        /// </summary>
        public readonly Diagnostic Diagnostic;

        /// <summary>
        /// Создать ошибку для показа в интерфейсе.
        /// </summary>
        /// <param name="text">Понятное пользователю описание.</param>
        /// <param name="reason">Вид события.</param>
        /// <param name="code">Числовой код ошибки.</param>
        public DisplayError(string text, EventId reason = EventId.OperationFailed, long code = 0) : base(text)
        {
            Diagnostic = new Diagnostic(reason, code);
        }

        /// <summary>
        /// Подготовить безопасный текст без адресов и содержимого исходного исключения.
        /// </summary>
        /// <param name="ex">Ошибка операции.</param>
        /// <returns>Пояснение, допустимое для показа пользователю.</returns>
        internal static string SafeMessage(Exception ex)
        {
            if (ex is DisplayError)
                return ex.Message;
            if (ex is Win32Exception windowsError)
                return "Ошибка Windows " + windowsError.NativeErrorCode + ".";
            if (ex is UnauthorizedAccessException)
                return "Windows отказала в доступе. Проверьте права.";
            return "Не удалось выполнить операцию (" + ex.GetType().Name + ").";
        }
    }
}
