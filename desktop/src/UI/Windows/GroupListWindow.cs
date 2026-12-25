// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <summary>
    /// Окно групп и проверки маршрутов до перехода к встроенной навигации.
    /// </summary>
    internal sealed class GroupListWindow : AppWindow
    {
        /// <summary>
        /// Открыть список, передав доступные измерения без повторного запуска сетевых запросов.
        /// </summary>
        /// <param name="data">Снимок настроек устройства.</param>
        /// <param name="running">Признак работы сетевой сессии.</param>
        /// <param name="checks">Последние результаты проверок выходов.</param>
        /// <param name="exits">Назначения, уже подтверждённые ядром.</param>
        /// <param name="observed">События с ответами за текущий сеанс.</param>
        /// <param name="saved">Действие после сохранения новой версии.</param>
        public GroupListWindow(ClientSettings data, bool running, IReadOnlyDictionary<string, ExitReading> checks,
            IReadOnlyDictionary<string, string> exits, IReadOnlyList<RouteObservation> observed, Action<ClientSettings> saved)
            : base(786, 714)
        {
            Text = "Маршруты";
            StartPosition = FormStartPosition.CenterParent;
            CancelButton = ButtonAt("", 724, 12, 42, 42, Close, Surface.Close, Glyph.Close);
            Place(new RoutesPage(scale, data, running, checks, exits, observed, saved), 24, 66, 752, 624);
        }

        /// <summary>
        /// Вывести заголовок раздела.
        /// </summary>
        /// <param name="e">Параметры события.</param>
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Theme.Write(e.Graphics, Text, Area(24, 12, 646, 42), Theme.Text, Px(22), true);
        }
    }
}
