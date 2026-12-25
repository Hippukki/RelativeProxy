// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Drawing;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <remarks>Компоновка выбирается по доступной ширине и высоте окна.</remarks>
    internal sealed partial class MainWindow
    {
        /// <summary>
        /// Признак готовности элементов к размещению.
        /// </summary>
        bool built;

        /// <summary>
        /// Область выбора протокола.
        /// </summary>
        Rectangle schemeArea;

        /// <summary>
        /// Область подписи профиля.
        /// </summary>
        Rectangle profileLabel;

        /// <summary>
        /// Границы секции параметров.
        /// </summary>
        Rectangle section;

        /// <summary>
        /// Область подсказки протокола.
        /// </summary>
        Rectangle protocolNote;

        /// <summary>
        /// Причина недоступности переключения протокола.
        /// </summary>
        string protocolTip = "";

        /// <summary>
        /// Левая граница содержимого в пикселях.
        /// </summary>
        int contentLeft;

        /// <summary>
        /// Правая граница содержимого в пикселях.
        /// </summary>
        int contentRight;

        /// <summary>
        /// Вертикальная координата разделителя.
        /// </summary>
        int ruleY;

        /// <summary>
        /// Разместить панели и поля по размеру окна.
        /// </summary>
        /// <param name="e">Сведения об изменении компоновки.</param>
        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (!built || WindowState == FormWindowState.Minimized)
                return;
            int width = (int)Math.Round(ClientSize.Width / scale), height = (int)Math.Round(ClientSize.Height / scale);
            if (width < 600 || height < 560)
                return;
            int margin = Math.Min(40, width / 25);
            bool wide = width >= 1100;
            int content = Math.Min(wide ? 1300 : 918, width - 2 * margin);
            int start = (width - content) / 2;
            contentLeft = Px(start);
            contentRight = Px(start + content);
            logs.SetBounds(WindowButtonLeft - Px(123), (Px(TitleHeight) - Px(38)) / 2, Px(114), Px(38));
            int trafficWidth = width < 720 ? 42 : 115;
            traffic.Text = width < 720 ? "" : "Трафик";
            traffic.SetBounds(logs.Left - Px(trafficWidth + 4), logs.Top, Px(trafficWidth), logs.Height);

            int x, w, y, h, bottom;
            if (wide)
            {
                int left = (int)(content * .402f);
                h = Math.Min(484, (int)Math.Round((height - 60) * .668));
                y = (height - h) / 2 + 30;
                profiles.Bounds = Area(start, y - 56, left, 42);
                routes.Bounds = Area(start + left + 32, y - 56, content - left - 32, 42);
                x = start + left + 32;
                w = content - left - 32;
                int top = h * 49 / 100;
                banner.Bounds = Area(start, y, left, top);
                readings.Bounds = Area(start, y + top + 16, left, h - top - 16);
                bottom = y + h + 25;
            }
            else
            {
                int board = Math.Min(860, height - 60), center = (height - board + 60) / 2;
                int nav = center - 60 + TitleHeight, col = (content - 16) / 2;
                profiles.Bounds = Area(start, nav, col, 43);
                routes.Bounds = Area(start + col + 16, nav, content - col - 16, 43);
                float r = board / 752f;
                x = start;
                w = content;
                y = center + (int)Math.Round(340 * r);
                h = (int)Math.Round(334 * r);
                int top = center + TitleHeight, stripY = center + (int)Math.Round(240 * r);
                banner.Bounds = Area(x, top, w, stripY - top - (int)Math.Round(12 * r));
                readings.Bounds = Area(x, stripY, w, (int)Math.Round(80 * r));
                bottom = y + h + (int)Math.Round(18 * r);
            }
            LayoutFields(x, y, w, h);
            ruleY = Px(bottom);
            int foot = bottom + Math.Max(5, Math.Min(16, (height - bottom - 36) / 2));
            guard.Bounds = Area(start - 6, foot, 214, 36);
            chrome.Bounds = Area(start + (content - 152) / 2 + 10, foot, 152, 36);
            restore.Bounds = Area(start + content - 174, foot, 180, 36);
            Invalidate();
        }

        /// <summary>
        /// Расположить поля подключения.
        /// </summary>
        /// <param name="x">Левый край секции.</param>
        /// <param name="y">Верхний край секции.</param>
        /// <param name="width">Ширина секции.</param>
        /// <param name="h">Высота секции.</param>
        void LayoutFields(int x, int y, int width, int h)
        {
            int gap = 18, col = (width - gap) / 2, right = x + col + gap, end = x + width, portWidth = Math.Max(136, width / 4);
            Func<int, int> row = offset => y + (int)Math.Round(h * offset / 334f);
            int choiceHeight = Math.Min(48, Math.Max(36, row(44) - y));
            int choiceX = end - 218, center = y + choiceHeight / 2;
            bool note = protocolTip.Length != 0;
            int titleY = center - (note ? 11 : 0);
            section = Area(x, titleY - 13, 191, 26);
            help.Bounds = Area(x + 194, titleY - 13, 30, 26);
            protocolNote = Area(x + 1, center + 2, choiceX - x - 10, 20);
            schemeArea = Area(choiceX, y, 218, choiceHeight);
            http.Bounds = Area(choiceX + 5, y + 5, 91, choiceHeight - 10);
            https.Bounds = Area(choiceX + 99, y + 5, 114, choiceHeight - 10);
            int fieldHeight = Math.Min(55, row(129) - row(81));
            int first = row(81), second = row(165);
            host.Parent.Bounds = Area(x, first, width - portWidth - gap, fieldHeight);
            port.Parent.Bounds = Area(end - portWidth, first, portWidth, fieldHeight);
            user.Parent.Bounds = Area(x, second, col, fieldHeight);
            secret.Bounds = Area(right, second, end - right, fieldHeight);

            int optionHeight = Math.Min(40, row(263) - row(225)), optionY = row(244) - optionHeight / 2;
            int editWidth = usingSavedLogin ? 110 : optionHeight;
            int actionOffset = Math.Min(col - editWidth - optionHeight - 6, usingSavedLogin ? 150 : 192);
            edit.Bounds = Area(x + actionOffset, optionY, editWidth, optionHeight);
            forget.Bounds = Area(x + actionOffset + editWidth + 5, optionY, optionHeight, optionHeight);
            profileLabel = Area(x, optionY, actionOffset - 4, optionHeight);
            remember.Bounds = Area(x, optionY, saved != null ? actionOffset - 4 : col, optionHeight);
            startup.Bounds = Area(right, optionY, end - right, optionHeight);
            int buttonHeight = Math.Min(62, row(334) - row(280)), testWidth = width / 3;
            test.Bounds = Area(x, y + h - buttonHeight, testWidth, buttonHeight);
            connect.Bounds = Area(x + testWidth + gap, y + h - buttonHeight, width - testWidth - gap, buttonHeight);
        }

        /// <summary>
        /// Нарисовать подпись над полем.
        /// </summary>
        /// <param name="g">Контекст рисования.</param>
        /// <param name="field">Поле ввода.</param>
        /// <param name="text">Подпись.</param>
        void FieldLabel(Graphics g, Control field, string text)
        {
            int labelH = Px(ClientSize.Height < Px(680) ? 21 : 25);
            Theme.Write(g, text, new Rectangle(field.Left + Px(2), field.Top - labelH - Px(1), field.Width - Px(4), labelH),
                Theme.Soft, 14 * scale);
        }

        /// <summary>
        /// Нарисовать заголовки и пояснения формы.
        /// </summary>
        /// <param name="e">Контекст и область перерисовки.</param>
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (!built)
                return;
            var g = e.Graphics;
            int middle = Px(TitleHeight * .5f), logo = Px(30), titleX = Px(71);
            Theme.Symbol(g, Glyph.Logo, Px(41), middle, logo, Theme.Text);
            using (var face = Theme.Font(20 * scale, true))
            {
                var width = TextRenderer.MeasureText(g, "Relative Proxy", face, Size.Empty, Theme.Base | TextFormatFlags.SingleLine).Width;
                TextRenderer.DrawText(g, "Relative Proxy", face, new Rectangle(titleX, middle - Px(20), width + Px(6), Px(40)),
                    Theme.Text, Theme.Row);
                int versionX = titleX + width + Px(12);
                if (versionX + Px(60) < traffic.Left)
                    Theme.Write(g, "v" + typeof(MainWindow).Assembly.GetName().Version.ToString(3), new Rectangle(versionX, middle - Px(18), Px(60), Px(39)), Theme.Hint, 13 * scale);
            }
            if (Managed)
            {
                var heading = Rectangle.FromLTRB(section.Left, section.Top, schemeArea.Right, section.Bottom + Px(14));
                Theme.Write(g, settings.Single ? "Одно подключение" : "Работа по правилам",
                    heading, Theme.Text, Px(19), true);
                var info = Rectangle.FromLTRB(heading.Left, heading.Bottom + Px(14), heading.Right, startup.Top - Px(10));
                var active = settings.Active;
                string text = active == null ? "Выберите доступный профиль в разделе «Подключения»." :
                    active.Name + "   ·   " + active.Server.Description + Environment.NewLine +
                    (settings.Single ? "Группы сохранены. Вернуться к ним можно при выборе подключения." :
                    "Прежние правила «Через прокси» используют этот сервер.");
                Theme.Write(g, text, info, Theme.Soft, Px(15), false, Theme.Wrap);
                return;
            }
            Theme.Write(g, "Параметры прокси", section, Theme.Text,
                Theme.FittedSize(g, "Параметры прокси", section.Width, 18 * scale, 16 * scale), true);
            if (protocolTip.Length > 0)
                Theme.Write(g, protocolTip, protocolNote, isBusy ? Theme.Hint : Theme.Soft,
                    Theme.FittedSize(g, protocolTip, protocolNote.Width, 13 * scale, 11 * scale, false));
            Theme.Rect(g, schemeArea, 12 * scale, Theme.Box, Theme.Stroke, scale);
            FieldLabel(g, host.Parent, "Адрес сервера");
            FieldLabel(g, port.Parent, "Порт");
            FieldLabel(g, user.Parent, "Логин");
            FieldLabel(g, secret, "Пароль");
            Theme.Line(g, Theme.Raised, contentLeft, ruleY, contentRight, ruleY, Math.Max(1f, scale));
            if (usingSavedLogin)
            {
                Theme.Symbol(g, Glyph.Lock, profileLabel.Left + Px(11), profileLabel.Top + profileLabel.Height / 2, Px(19), Theme.Mint);
                var caption = profileLabel;
                caption.X += Px(29);
                caption.Width -= Px(29);
                Theme.Write(g, "Вход сохранён", caption, Theme.Soft,
                    Theme.FittedSize(g, "Вход сохранён", caption.Width, 14 * scale, 11 * scale, false));
            }
        }
    }
}
