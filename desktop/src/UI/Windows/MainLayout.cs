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
            var button = ActionButton(title, () => Navigate(target), Surface.Bare, icon, 15);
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
            int side = width < 820 ? 181 : width < 1000 ? 195 : 216;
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
            int start = TitleHeight + (height > 700 ? 22 : 10);
            int navWidth = side - 2 * inset;
            int rowTop = height - (height < 520 ? 44 : height < 650 ? 56 : 76);
            int secondary = height > 690 ? 44 : height < 520 ? 34 : 39;
            startup.Bounds = Area(inset + 8, rowTop, navWidth - 10, 36);
            foreach (var button in new[] { restore, guard, chrome, logs })
            {
                rowTop -= secondary;
                button.Bounds = Area(inset, rowTop, navWidth, secondary - 3);
            }

            // Windows может ограничить даже минимальное окно рабочей областью удалённого экрана.
            int preferredStep = height > 700 ? 54 : 46;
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
            bool compact = width < 830;
            verify.Text = compact ? "" : "Проверить маршрут";
            int buttonWidth = Px(compact ? 42 : 195);
            int top = (Px(TitleHeight) - Px(38)) / 2;
            verify.SetBounds(WindowButtonLeft - buttonWidth - Px(9), top, buttonWidth, Px(38));
        }

        /// <summary>
        /// Оставить главное действие над списком, а для остальных разделов использовать всю высоту.
        /// </summary>
        /// <param name="width">Ширина окна в единицах интерфейса.</param>
        /// <param name="height">Высота окна в единицах интерфейса.</param>
        /// <param name="side">Ширина левого меню.</param>
        void LayoutContent(int width, int height, int side)
        {
            int margin = width < 820 ? 16 : 28;
            int body = Math.Min(1120, width - side - 2 * margin);
            int left = side + (width - side - body) / 2;
            contentLeft = Px(left);
            int top = TitleHeight + (height > 690 ? 15 : 9);
            int bottom = height - 12;
            int hero = height >= 690 ? 154 : height < 520 ? 123 : 134;
            banner.Bounds = Area(left, top, body, hero);
            int action = height >= 690 ? 49 : 42;
            connect.Bounds = Area(left, top + hero + 9, body, action);
            var first = top + hero + action + 23;
            int pageWidth = body + Math.Min(margin - 6, 16);
            overview.Bounds = Area(left, first, pageWidth, Math.Max(1, bottom - first));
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
            Theme.Line(graphics, Theme.Stroke, divider, 0, divider, ClientSize.Height, Math.Max(1, scale));
            Theme.Line(graphics, Theme.Stroke, divider, Px(TitleHeight), Width - 1, Px(TitleHeight), Math.Max(1, scale));
            Theme.Symbol(graphics, Glyph.Logo, Px(28), middle, Px(28), Theme.Mint);
            var brand = new Rectangle(Px(49), 0, divider - Px(56), Px(TitleHeight));
            Theme.Write(graphics, "Relative Proxy", brand, Theme.Text,
                Theme.FittedSize(graphics, "Relative Proxy", brand.Width, 18 * scale, 13 * scale), true);
            var head = new Rectangle(contentLeft, 0, Math.Max(1, verify.Left - contentLeft - Px(8)), Px(TitleHeight));
            var title = navigation[(int)section].Text;
            Theme.Write(graphics, title, head, Theme.Text, Theme.FittedSize(graphics, title, head.Width, 23 * scale, 15 * scale), true);
            int lineY = logs.Top - Px(10);
            Theme.Line(graphics, Theme.Stroke, Px(20), lineY, divider - Px(20), lineY, Math.Max(1, scale));
            if (Height > Px(650))
                Theme.Write(graphics, "v" + typeof(MainWindow).Assembly.GetName().Version.ToString(3),
                    new Rectangle(Px(24), Height - Px(38), divider - Px(32), Px(26)), Theme.Hint, 12 * scale);
            if (pendingSettings)
                Theme.Circle(graphics, navigation[0].Right - Px(12), navigation[0].Top + Px(12), Px(4), Theme.Amber);
        }
    }
}
