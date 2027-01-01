// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

namespace RelativeProxy
{
    /// <summary>
    /// Проверенные сведения об одном соединении и признаки учтённых ошибок.
    /// </summary>
    internal sealed class NetworkFlow
    {
        /// <summary>
        /// Виртуальный интерфейс или локальная проверка выхода, без метки профиля.
        /// </summary>
        public string Input;

        /// <summary>
        /// Распознанный прикладной протокол.
        /// </summary>
        public string Protocol;

        /// <summary>
        /// Вид транспорта TCP или UDP.
        /// </summary>
        public string Network;

        /// <summary>
        /// Адрес назначения, полученный с виртуального интерфейса.
        /// </summary>
        public string Inbound;

        /// <summary>
        /// Конечная точка исходящего соединения.
        /// </summary>
        public string Target;

        /// <summary>
        /// Домен, установленный для этого соединения.
        /// </summary>
        public string Domain;

        /// <summary>
        /// Источник доменного имени.
        /// </summary>
        public string Source;

        /// <summary>
        /// Решение о направлении трафика.
        /// </summary>
        public string Route;

        /// <summary>
        /// Категория приложения без локального пути.
        /// </summary>
        public string Application;

        /// <summary>
        /// Номер сработавшего правила ядра.
        /// </summary>
        public string Rule;

        /// <summary>
        /// Тип запроса DNS.
        /// </summary>
        public string Query;

        /// <summary>
        /// Сбой соединения уже учтён в сводке.
        /// </summary>
        public bool HasIssue;

        /// <summary>
        /// Ошибка HTTP уже учтена.
        /// </summary>
        public bool HttpError;

        /// <summary>
        /// Тайм-аут уже учтён.
        /// </summary>
        public bool TimedOut;

        /// <summary>
        /// Сбой открытия соединения уже учтён.
        /// </summary>
        public bool OpenError;

        /// <summary>
        /// Ошибка передачи уже учтена.
        /// </summary>
        public bool StreamError;
    }
}
