// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Drawing;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <summary>
    /// Окно настройки связи с расширением Chrome.
    /// </summary>
    internal sealed class ChromeWindow : AppWindow
    {
        /// <summary>
        /// Координатор публикации региона.
        /// </summary>
        readonly ChromeRegion region;

        /// <summary>
        /// Кнопка переключения связи.
        /// </summary>
        readonly AppButton toggle;

        /// <summary>
        /// Кнопка копирования пути расширения.
        /// </summary>
        readonly AppButton copyPath;

        /// <summary>
        /// Кнопка копирования адреса настроек Chrome.
        /// </summary>
        readonly AppButton copyAddress;

        /// <summary>
        /// Таймер обновления состояния.
        /// </summary>
        readonly Timer timer = new Timer { Interval = 500 };

        /// <summary>
        /// Оставшееся число тактов показа подтверждения.
        /// </summary>
        int feedback;

        /// <summary>
        /// Последний показанный заголовок.
        /// </summary>
        string lastTitle;

        /// <summary>
        /// Последнее показанное пояснение.
        /// </summary>
        string lastDetail;

        /// <summary>
        /// Создать окно настройки расширения.
        /// </summary>
        /// <param name="link">Координатор связи с Chrome.</param>
        public ChromeWindow(ChromeRegion link) : base(536, 620, Theme.Scale(620, 620))
        {
            region = link;
            Text = "Регион Chrome · " + Program.Title;
            StartPosition = FormStartPosition.CenterParent;
            var close = ButtonAt("", 478, 15, 38, 38, Close, Surface.Close, Glyph.Close);
            close.AccessibleName = "Закрыть";
            CancelButton = close;
            copyAddress = ButtonAt("Адрес", 395, 238, 115, 36, () => Copy(false), Surface.Secondary, Glyph.Copy, 13);
            copyPath = ButtonAt("Путь", 395, 300, 115, 36, () => Copy(true), Surface.Secondary, Glyph.Folder, 13);
            copyAddress.AccessibleName = "Скопировать адрес chrome://extensions";
            copyPath.AccessibleName = "Скопировать путь к папке extension";
            toggle = ButtonAt("", 26, 424, 484, 49, Change, Surface.Main, Glyph.Globe, 15);
            ButtonAt("Запустить Chrome без QUIC", 26, 550, 484, 44, LaunchChrome,
                Surface.Secondary, Glyph.Globe, 14);
            ActiveControl = toggle;
            RefreshState();
            timer.Tick += (sender, args) =>
            {
                if (feedback > 0 && --feedback == 0)
                {
                    copyPath.Text = "Путь";
                    copyAddress.Text = "Адрес";
                }
                RefreshState();
            };
            timer.Start();
        }

        /// <summary>
        /// Обновить подписи при изменении связи.
        /// </summary>
        void RefreshState()
        {
            string title = region.Title, detail = region.Detail;
            if (lastTitle == title && lastDetail == detail)
                return;
            lastTitle = title;
            lastDetail = detail;
            toggle.Text = region.Enabled ? "Отключить связь с Chrome" : "Включить связь с Chrome";
            toggle.Style = region.Enabled ? Surface.Secondary : Surface.Main;
            AccessibleDescription = title + ". " + detail;
            Invalidate();
        }

        /// <summary>
        /// Поместить в буфер путь или адрес настроек.
        /// </summary>
        /// <param name="folder">Истина для папки расширения, ложь для адреса настроек.</param>
        void Copy(bool folder)
        {
            try
            {
                Clipboard.SetText(folder ? ChromeRegion.Extension : "chrome://extensions");
                copyPath.Text = folder ? "Готово" : "Путь";
                copyAddress.Text = folder ? "Адрес" : "Готово";
                feedback = 4;
            }
            catch
            {
                Prompt.Tell(this, "Буфер обмена занят", "Повторите копирование или откройте папку extension вручную.",
                 Notice.Caution);
            }
        }

        /// <summary>
        /// Запустить новый сеанс Chrome без QUIC после закрытия работающих экземпляров.
        /// </summary>
        void LaunchChrome()
        {
            try
            {
                ChromeLauncher.StartWithoutQuic();
            }
            catch (Exception error)
            {
                Prompt.Tell(this, "Не удалось запустить Chrome",
                    error is DisplayError ? error.Message : "Проверьте установку Chrome и повторите запуск.",
                    Notice.Caution);
            }
        }

        /// <summary>
        /// Запросить согласие при включении и изменить состояние связи.
        /// </summary>
        void Change()
        {
            bool add = !region.Enabled;
            if (add && !Prompt.Ask(this, "Связать Desktop и Chrome?",
                "Desktop зарегистрирует модуль связи для текущего пользователя Windows. " +
                    "При подключении к туннелю и расширению GeoJS получит IP каждого используемого браузером прокси и VPN.\n\n" +
                    "Chrome получит названия групп, правила сайтов, регион и примерные координаты. " +
                    "Сайтам потребуется разрешение на геолокацию. Связь можно отключить здесь.",
                "Включить связь", Notice.Information))
                return;
            try
            {
                region.SetEnabled(add);
                RefreshState();
            }
            catch
            {
                Prompt.Tell(this, "Связь не изменена", "Проверьте, что рядом с программой есть папки bridge и extension, " +
                    "а настройки Chrome доступны для записи.",
                 Notice.Caution);
            }
        }

        /// <summary>
        /// Нарисовать шаг инструкции.
        /// </summary>
        /// <param name="graphics">Контекст рисования.</param>
        /// <param name="top">Верхняя граница шага.</param>
        /// <param name="index">Номер шага.</param>
        /// <param name="title">Заголовок.</param>
        /// <param name="body">Пояснение.</param>
        void Step(Graphics graphics, int top, int index, string title, string body)
        {
            Theme.Circle(graphics, Px(40), Px(top + 12), Px(13), Theme.Raised);
            Theme.Write(graphics, index.ToString(), Area(27, top - 1, 26, 26), Theme.Mint, 13 * scale,
                true, Theme.Row | TextFormatFlags.HorizontalCenter);
            Theme.Write(graphics, title, Area(66, top - 2, 320, 24), Theme.Text, 14 * scale, true);
            Theme.Write(graphics, body, Area(66, top + 21, 322, 22), Theme.Soft, 13 * scale);
        }

        /// <summary>
        /// Нарисовать состояние и инструкцию по настройке.
        /// </summary>
        /// <param name="eventArgs">Контекст и область перерисовки.</param>
        protected override void OnPaint(PaintEventArgs eventArgs)
        {
            base.OnPaint(eventArgs);
            var graphics = eventArgs.Graphics;
            Theme.Symbol(graphics, Glyph.Globe, Px(39), Px(35), Px(24), Theme.Mint);
            Theme.Write(graphics, "Регион в Chrome", Area(64, 14, 380, 42), Theme.Text, 22 * scale, true);
            Theme.Write(graphics, "Язык, часовой пояс и геолокация по IP выхода.", Area(26, 59, 484, 26), Theme.Soft, 15 * scale);
            Theme.Rect(graphics, Area(26, 100, 484, 74), 13 * scale, Theme.Box, Theme.Stroke, scale);
            Theme.Circle(graphics, Px(47), Px(123), Px(5), region.Ready ? Theme.Mint : region.Connected ? Theme.Sky : Theme.Hint);
            Theme.Write(graphics, lastTitle, Area(62, 110, 433, 26), Theme.Text,
                Theme.FittedSize(graphics, lastTitle, Px(433), 16 * scale, 12 * scale), true);
            Theme.Write(graphics, lastDetail, Area(43, 137, 454, 24), Theme.Soft,
                Theme.FittedSize(graphics, lastDetail, Px(454), 13 * scale, 11 * scale, false));
            Theme.Write(graphics, "Первая настройка", Area(26, 188, 482, 32), Theme.Text, 17 * scale, true);
            Step(graphics, 234, 1, "Откройте chrome://extensions", "Включите «Режим разработчика».");
            Step(graphics, 296, 2, "Загрузите расширение из папки", "Выберите папку extension рядом с клиентом.");
            Theme.Write(graphics, "Выберите «С Desktop» в расширении. Подключитесь на ПК и обновите вкладки.",
                Area(26, 360, 484, 52), Theme.Soft, 14 * scale, false, Theme.Wrap);
            Theme.Write(graphics, "При ошибках HTTP/3 полностью закройте Chrome. " +
                "Кнопка ниже отключает QUIC для всех сайтов до выхода из браузера.",
                Area(26, 486, 484, 58), Theme.Soft, 14 * scale, false, Theme.Wrap);
        }

        /// <summary>
        /// Остановить таймер окна настройки.
        /// </summary>
        /// <param name="disposing">Истина при явном освобождении управляемых ресурсов.</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing)
                timer?.Dispose();
            base.Dispose(disposing);
        }
    }
}
