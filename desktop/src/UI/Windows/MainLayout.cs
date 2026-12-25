// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Drawing;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <remarks>Боковое меню, заголовок и содержимое используют единый масштаб окна.</remarks>
    internal sealed partial class MainWindow
    {
        /// <summary>
        /// Разрешение компоновки после создания всех элементов.
        /// </summary>
        bool built;

        /// <summary>
        /// Кнопки разделов в порядке сочетаний клавиш.
        /// </summary>
        readonly AppButton[] navigation;

        /// <summary>
        /// Быстрая проверка маршрута без открытия сайта.
        /// </summary>
        readonly AppButton verify;

        /// <summary>
        /// Основная команда списков подключений и маршрутов.
        /// </summary>
        readonly AppButton create;

        /// <summary>
        /// Левая граница команд заголовка.
        /// </summary>
        int headEnd;

        /// <summary>
        /// Постоянный обзор действующего сеанса.
        /// </summary>
        readonly OverviewPage overview;

        /// <summary>
        /// Видимая область выбранного раздела.
        /// </summary>
        PageColumn page;

        /// <summary>
        /// Выбранный раздел главного окна.
        /// </summary>
        DesktopPage section;

        /// <summary>
        /// Положение разделителя бокового меню в пикселях.
        /// </summary>
        int divider;

        /// <summary>
        /// Левая граница правой части окна.
        /// </summary>
        int contentLeft;

        /// <summary>
        /// Добавить дополнительное действие в нижнюю часть бокового меню.
        /// </summary>
        /// <param name="title">Заголовок элемента.</param>
        /// <param name="action">Обработчик нажатия.</param>
        /// <param name="icon">Графический символ.</param>
        /// <param name="order">Позиция в порядке перехода клавишей Tab.</param>
        /// <returns>Созданная кнопка.</returns>
        AppButton SideButton(string title, Action action, Glyph icon, int order)
        {
            var button = ActionButton(title, action, Surface.Bare, icon, 13, false);
            button.BackColor = Theme.Sidebar;
            button.TabIndex = order;
            button.TextAlign = ContentAlignment.MiddleLeft;
            Hint(button, title);
            return button;
        }

        /// <summary>
        /// Создать кнопку перехода с подписью для программы экранного доступа.
        /// </summary>
        /// <param name="title">Заголовок элемента.</param>
        /// <param name="target">Нужный раздел окна.</param>
        /// <param name="icon">Графический символ.</param>
        /// <returns>Кнопка раздела.</returns>
        AppButton Nav(string title, DesktopPage target, Glyph icon)
        {
            int number = (int)target + 1;
            var button = ActionButton(title, () => Navigate(target), Surface.Bare, icon, 14, false);
            button.BackColor = Theme.Sidebar;
            button.TabIndex = number;
            button.TextAlign = ContentAlignment.MiddleLeft;
            Hint(button, title + " · Ctrl+" + number);
            return button;
        }

        /// <summary>
        /// Обработать сочетания клавиш и передать системные команды родительскому окну.
        /// </summary>
        /// <param name="msg">Сообщение Windows.</param>
        /// <param name="keys">Нажатая комбинация.</param>
        /// <returns>Признак обработки команды.</returns>
        protected override bool ProcessCmdKey(ref Message msg, Keys keys)
        {
            if ((keys & Keys.Modifiers) == Keys.Control && Enabled)
            {
                var code = keys & Keys.KeyCode;
                if (code >= Keys.D1 && code <= Keys.D4)
                {
                    Navigate((DesktopPage)(code - Keys.D1));
                    return true;
                }
                if (code == Keys.K)
                {
                    Verify();
                    return true;
                }
                if (code == Keys.L)
                {
                    ShowJournal();
                    return true;
                }
            }
            return base.ProcessCmdKey(ref msg, keys);
        }

        /// <summary>
        /// Разместить навигацию и закрепить действие подключения над прокручиваемым содержимым.
        /// </summary>
        /// <param name="eventArgs">Параметры события.</param>
        protected override void OnLayout(LayoutEventArgs eventArgs)
        {
            base.OnLayout(eventArgs);
            if (!built || WindowState == FormWindowState.Minimized)
                return;
            int width = (int)Math.Round(ClientSize.Width / scale);
            int height = (int)Math.Round(ClientSize.Height / scale);
            bool collapse = width < 625 || width < 825 && height < 665;
            int side = collapse ? 72 : width < 820 ? 181 : width < 1000 ? 195 : 216;
            divider = Px(side);
            LayoutNavigation(width, height, side);
            LayoutVerifyButton(width);
            LayoutContent(width, height, side);
        }

        /// <summary>
        /// Разместить основное меню в свободном месте над нижними действиями.
        /// </summary>
        /// <param name="width">Ширина окна в единицах интерфейса.</param>
        /// <param name="height">Высота окна в единицах интерфейса.</param>
        /// <param name="side">Ширина левого меню.</param>
        void LayoutNavigation(int width, int height, int side)
        {
            int inset = width < 820 ? 8 : 14;
            foreach (var item in navigation)
                item.IconOnly = side == 72;
            foreach (var item in new[] { logs, chrome, transfer, preferences, guard })
                item.IconOnly = side == 72;
            int start = TitleHeight + (height > 700 ? 22 : 10);
            int navWidth = side - 2 * inset;
            int footer = height < 520 ? 36 : 58;
            int footerTop = height - footer - (height < 520 ? 6 : 16);
            guard.Bounds = Area(inset, footerTop, navWidth, footer);
            int rowTop = footerTop - (height < 520 ? 12 : 22);
            int secondary = height > 690 ? 41 : height < 520 ? 32 : 37;
            foreach (var button in new[] { preferences, chrome, transfer, logs })
            {
                rowTop -= secondary;
                button.Bounds = Area(inset, rowTop, navWidth, secondary - 3);
            }

            // Windows может ограничить даже минимальное окно рабочей областью удалённого экрана.
            int preferredStep = height > 700 ? 52 : 46;
            int step = Math.Min(preferredStep, (rowTop - start - 14) / navigation.Length);
            for (int index = 0; index < navigation.Length; index++)
                navigation[index].Bounds = Area(inset, start + index * step, navWidth, Math.Max(1, step - 6));
        }

        /// <summary>
        /// Свернуть подпись проверки маршрута, оставив доступную кнопку на узком экране.
        /// </summary>
        /// <param name="width">Ширина окна в единицах интерфейса.</param>
        void LayoutVerifyButton(int width)
        {
            bool add = page?.AddItem != null;
            bool search = section == DesktopPage.Home || section == DesktopPage.Routes;
            int top = (Px(TitleHeight) - Px(40)) / 2;
            int right = WindowButtonLeft - Px(10);
            int addWidth = Px(width < 755 ? 42 : 124);
            create.IconOnly = width < 755;
            create.SetBounds(right - addWidth, top, addWidth, Px(40));
            if (add)
                right = create.Left - Px(10);
            verify.IconOnly = width < (add ? 970 : 830);
            int buttonWidth = Px(verify.IconOnly ? 42 : 195);
            verify.SetBounds(right - buttonWidth, top, buttonWidth, Px(40));
            headEnd = search ? verify.Left : right;
        }

        /// <summary>
        /// Оставить главное действие над списком, а для остальных разделов использовать всю высоту.
        /// </summary>
        /// <param name="width">Ширина окна в единицах интерфейса.</param>
        /// <param name="height">Высота окна в единицах интерфейса.</param>
        /// <param name="side">Ширина левого меню.</param>
        void LayoutContent(int width, int height, int side)
        {
            int margin = width < 820 ? 16 : width < 1000 ? 23 : 32;
            int body = Math.Min(1120, width - side - 2 * margin);
            int left = side + (width - side - body) / 2;
            contentLeft = Px(left);
            bool low = height < 665 && body >= 535;
            bool spacious = height >= 780;
            int top = TitleHeight + (spacious ? 13 : 7);
            int bottom = height - (low ? 7 : 12);
            int hero = low ? 111 : spacious ? 194 : 165;
            banner.Bounds = Area(left, top, body, hero);
            int actionWidth = needsRecovery ? 202 : 144;
            int actionHeight = spacious ? 41 : 38;
            int actionTop = low ? (hero - actionHeight) / 2 : hero - actionHeight - (spacious ? 21 : 12);
            int actionLeft = low ? Px(body - actionWidth) - banner.Inset : banner.Inset;
            connect.SetBounds(actionLeft, Px(actionTop), Px(actionWidth), Px(actionHeight));
            int first = top + hero + (spacious ? 15 : 7);
            int scrollSpace = Math.Min(Px(margin - 3), SystemInformation.VerticalScrollBarWidth + Px(2));
            int pageWidth = body + (int)Math.Round(scrollSpace / scale);
            overview.Bounds = Area(left, first, pageWidth, Math.Max(1, bottom - first));
            overview.FitSummary();
            if (page != null && page != overview)
                page.Bounds = Area(left, top, pageWidth, Math.Max(1, bottom - top));
        }

        /// <summary>
        /// Нарисовать название приложения, заголовок раздела и разделители.
        /// </summary>
        /// <param name="eventArgs">Параметры события.</param>
        protected override void OnPaint(PaintEventArgs eventArgs)
        {
            base.OnPaint(eventArgs);
            if (!built)
                return;
            var graphics = eventArgs.Graphics;
            int middle = Px(TitleHeight * .5f);
            using (var panel = new SolidBrush(Theme.Sidebar))
                graphics.FillRectangle(panel, 1, 1, divider - 1, ClientSize.Height - 2);
            Theme.Line(graphics, Theme.Stroke, divider, 0, divider, ClientSize.Height, Math.Max(1, scale));
            Theme.Rect(graphics, Area(19, TitleHeight / 2 - 17, 34, 34), Px(9), Theme.Ink, Color.Transparent);
            Theme.Symbol(graphics, Glyph.Logo, Px(36), middle, Px(23), Theme.Text);
            var brand = new Rectangle(Px(61), 0, divider - Px(69), Px(TitleHeight));
            if (brand.Width > Px(64))
                Theme.Write(graphics, "Relative Proxy", brand, Theme.Text,
                    Theme.FittedSize(graphics, "Relative Proxy", brand.Width, 17 * scale, 13 * scale), true);
            var head = new Rectangle(contentLeft, 0, Math.Max(1, headEnd - contentLeft - Px(8)), Px(TitleHeight));
            var title = navigation[(int)section].Text;
            Theme.Write(graphics, title, head, Theme.Text, Theme.FittedSize(graphics, title, head.Width, 26 * scale, 15 * scale), true);
            int lineY = guard.Top - Px(8);
            Theme.Line(graphics, Theme.Stroke, Px(20), lineY, divider - Px(20), lineY, Math.Max(1, scale));
            if (pendingSettings)
                Theme.Circle(graphics, navigation[0].Right - Px(12), navigation[0].Top + Px(12), Px(4), Theme.Amber);
        }
    }
}
