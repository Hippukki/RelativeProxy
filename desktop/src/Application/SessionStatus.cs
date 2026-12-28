// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;

namespace RelativeProxy
{
    /// <summary>
    /// Модель состояния подключения для главного окна.
    /// </summary>
    internal sealed class SessionStatus
    {
        /// <summary>
        /// Текущий код состояния интерфейса.
        /// </summary>
        public string Code { get; private set; } = "OFF";

        /// <summary>
        /// Признак хотя бы одной успешной проверки туннеля в этом сеансе.
        /// </summary>
        public bool HasBeenOnline { get; private set; }

        /// <summary>
        /// Признак состояния, требующего внимания пользователя.
        /// </summary>
        public bool IsWarning => IsWarningCode(Code);

        /// <summary>
        /// Определить необходимость предупреждения, в том числе для локальной ошибки настроек.
        /// </summary>
        /// <param name="code">Код состояния.</param>
        /// <returns>Требуется обратить внимание пользователя на состояние сети или ошибку.</returns>
        public static bool IsWarningCode(string code) =>
            code is "ERROR" or "HELD" or "UNSAFE" or "RECOVER" or "DEGRADED" or "PARTIAL";

        /// <summary>
        /// Признак отображения активной блокировки в интерфейсе.
        /// </summary>
        public bool GuardActive =>
            Code == "GUARD" || Code == "AUTH" || Code == "STARTING" || Code == "ONLINE" || Code == "HELD" ||
            Code == "PARTIAL";

        /// <summary>
        /// Сбросить признак успешного подключения перед новым сеансом.
        /// </summary>
        public void BeginSession()
        {
            HasBeenOnline = false;
        }

        /// <summary>
        /// Обновить состояние и запомнить успешный выход в сеть.
        /// </summary>
        /// <param name="code">Код состояния.</param>
        public void SetCode(string code)
        {
            Code = code;
            if (code == "ONLINE" || code == "PARTIAL")
                HasBeenOnline = true;
        }

        /// <summary>
        /// Определить необходимость восстановления после сбоя.
        /// </summary>
        /// <param name="failure">Причина остановки сеанса.</param>
        /// <returns>Истина, если фильтры Windows могли остаться активными.</returns>
        public bool RequiresRecovery(Exception failure)
        {
            // Сетевой процесс может завершиться после установки фильтров ещё до статуса ONLINE.
            return !(failure is DisplayError) || HasBeenOnline ||
                Code == "GUARD" || Code == "AUTH" || Code == "STARTING" || Code == "DEGRADED";
        }

        /// <summary>
        /// Проверить, завершает ли сообщение сеанс.
        /// </summary>
        /// <param name="code">Код состояния.</param>
        /// <returns>Истина для штатной остановки, ошибки или запроса восстановления.</returns>
        public static bool IsTerminal(string code) =>
            code == "STOPPED" || code == "ERROR" || code == "RECOVER";
    }
}
