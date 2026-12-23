// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Drawing;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <summary>
    /// Окно проверки маршрута без сетевых запросов.
    /// </summary>
    internal sealed class RoutePreview : AppWindow
    {
        /// <summary>
        /// Поле сайта.
        /// </summary>
        readonly TextBox domain;

        /// <summary>
        /// Поле имени программы.
        /// </summary>
        readonly TextBox program;

        /// <summary>
        /// Снимок правил редактора.
        /// </summary>
        readonly TrafficPlan plan;

        /// <summary>
        /// Название выбранного маршрута.
        /// </summary>
        string routeLabel = "Укажите домен, программу или оба значения.";

        /// <summary>
        /// Основание выбора или ошибка ввода.
        /// </summary>
        string explanation = "Проверка выполняется без запросов к сети.";

        /// <summary>
        /// Цвет результата.
        /// </summary>
        Color accent = Theme.Soft;

        /// <summary>
        /// Подготовить проверку по текущему черновику.
        /// </summary>
        /// <param name="draft">Снимок маршрутов.</param>
        public RoutePreview(TrafficPlan draft) : base(524, 406)
        {
            plan = draft;
            Text = "Проверить правило";
            StartPosition = FormStartPosition.CenterParent;
            CancelButton = ButtonAt("", 467, 13, 38, 38, Close, Surface.Close, Glyph.Close);
            domain = Place(new ServerField(scale, "Сайт", "example.org", 2048, Glyph.Globe, 468), 28, 92, 468, 40).Input;
            program = Place(new ServerField(scale, "Программа", "chrome.exe", 255, Glyph.Apps, 468), 28, 172, 468, 40).Input;
            AcceptButton = ButtonAt("Проверить", 28, 329, 468, 48, CheckRule, Surface.Main, Glyph.Pulse, 15);
            domain.TextChanged += ClearResult;
            program.TextChanged += ClearResult;
            ActiveControl = domain;
        }

        /// <summary>
        /// Скрыть прежний результат после изменения ввода.
        /// </summary>
        /// <param name="sender">Источник события.</param>
        /// <param name="e">Данные события.</param>
        void ClearResult(object sender, EventArgs e)
        {
            accent = Theme.Soft;
            routeLabel = "Нажмите «Проверить»";
            explanation = "Проверка выполняется без запросов к сети.";
            Invalidate();
        }

        /// <summary>
        /// Определить маршрут и показать сработавшее правило.
        /// </summary>
        void CheckRule()
        {
            try
            {
                string applicationName = program.Text.Trim().Length == 0 ? null : RouteEntry.AppName(program.Text);
                string domainName = domain.Text.Trim().Length == 0 ? null : RouteEntry.Domain(domain.Text);
                if (applicationName == null && domainName == null)
                    throw new DisplayError("Введите домен или имя программы.");
                var match = plan.Match(applicationName, domainName);
                bool proxy = match?.Proxy ?? plan.DefaultProxy;
                routeLabel = proxy ? "Через прокси" : "Напрямую";
                accent = proxy ? Theme.Mint : Theme.Sky;
                explanation = match == null ? "Маршрут по умолчанию" : (match.App ? "Программа  ·  " : "Сайт  ·  ") + match.Name;
            }
            catch (DisplayError ex)
            {
                accent = Theme.Amber;
                routeLabel = "Проверьте ввод";
                explanation = ex.Message;
            }
            Invalidate();
        }

        /// <summary>
        /// Нарисовать форму проверки и результат.
        /// </summary>
        /// <param name="e">Контекст и область перерисовки.</param>
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            Theme.Write(g, Text, Area(28, 14, 430, 42), Theme.Text, 21 * scale, true);
            Theme.Write(g, "Сайт", Area(28, 60, 468, 26), Theme.Soft, 14 * scale);
            Theme.Write(g, "Программа", Area(28, 140, 468, 26), Theme.Soft, 14 * scale);
            Theme.Rect(g, Area(28, 228, 468, 83), 11 * scale, Theme.Box, Theme.Stroke, scale);
            Theme.Write(g, routeLabel, Area(43, 236, 438, 31), accent, 16 * scale, true);
            Theme.Write(g, explanation, Area(43, 265, 438, 40), Theme.Soft, 13 * scale, false, Theme.Wrap);
        }
    }
}
