// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <summary>
    /// Одноразовый обмен согласованным набором после сверки кода на двух устройствах.
    /// </summary>
    internal sealed class PairWindow : AppWindow
    {
        /// <summary>
        /// Частная сеть для одноразового сервера.
        /// </summary>
        readonly PairNetwork lan;

        /// <summary>
        /// Признак выбранного формата RP2.
        /// </summary>
        readonly bool extended;

        /// <summary>
        /// Состав передачи без реквизитов и ссылок.
        /// </summary>
        readonly string summary;

        /// <summary>
        /// Сборка пакета после разрешения пользователя.
        /// </summary>
        readonly Func<byte[]> build;

        /// <summary>
        /// Подтверждение совпадения кода и завершение обмена.
        /// </summary>
        readonly AppButton action;

        /// <summary>
        /// Обновление оставшегося времени.
        /// </summary>
        readonly Timer ticker = new Timer { Interval = 300 };

        /// <summary>
        /// Сервер единственной попытки переноса.
        /// </summary>
        PairServer server;

        /// <summary>
        /// Одноразовое приглашение для сканирования.
        /// </summary>
        Bitmap qr;

        /// <summary>
        /// Шестизначный код сверки в рамках обмена.
        /// </summary>
        string code = "";

        /// <summary>
        /// Итог передачи без сетевых данных.
        /// </summary>
        string result = "";

        /// <summary>
        /// Подготовить согласованный пользователем сеанс переноса.
        /// </summary>
        /// <param name="lan">Выбранная частная сеть.</param>
        /// <param name="extended">Признак формата RP2.</param>
        /// <param name="summary">Описание набора без реквизитов.</param>
        /// <param name="build">Подготовка пакета после подтверждения.</param>
        public PairWindow(PairNetwork lan, bool extended, string summary, Func<byte[]> build) : base(566, 605)
        {
            this.lan = lan;
            this.extended = extended;
            this.summary = summary;
            this.build = build;
            Text = extended ? "Перенос на Android · RP2" : "Совместимый перенос · RP1";
            StartPosition = FormStartPosition.CenterParent;
            CancelButton = ButtonAt("", 510, 14, 38, 38, Close, Surface.Close, Glyph.Close);
            ((AppButton)CancelButton).AccessibleName = "Закрыть";
            ButtonAt("Закрыть", 28, 529, 152, 50, Close, Surface.Secondary);
            action = ButtonAt("Подготовка…", 193, 529, 345, 50, Advance, Surface.Main, Glyph.Right, 15);
            action.Enabled = false;
            ticker.Tick += (sender, args) => Invalidate();
            FormClosed += (sender, args) =>
            {
                ticker.Dispose();
                server?.Dispose();
                qr?.Dispose();
            };
            Shown += (sender, args) => BeginTransfer();
        }

        /// <summary>
        /// Разрешить передачу только после сверки кода либо закрыть завершённый сеанс.
        /// </summary>
        void Advance()
        {
            if (result != "")
            {
                Close();
                return;
            }
            if (code != "")
            {
                action.Enabled = false;
                action.Text = "Передача…";
                server.Allow();
            }
        }

        /// <summary>
        /// Создать временный сервер и показать стадии передачи на потоке окна.
        /// </summary>
        async void BeginTransfer()
        {
            action.Text = "Подготовка…";
            bool ok = false;
            try
            {
                server = await Task.Run(() => new PairServer(lan, extended));
                if (IsDisposed)
                {
                    server.Dispose();
                    await Task.Run(() => server.Serve(_ => { }, () => null));
                    return;
                }
                var session = server;
                var transfer = Task.Run(() => session.Serve(value => BeginInvoke(new Action(() =>
                {
                    if (IsDisposed || result != "")
                        return;
                    code = value;
                    action.Text = "Код совпадает, передать";
                    action.Enabled = true;
                    Invalidate();
                })), build));
                qr = MakeQr(session.Qr, Px(302));
                action.Text = "Жду сканирования";
                ticker.Start();
                Invalidate();
                ok = await transfer;
            }
            catch { server?.Dispose(); }
            if (IsDisposed)
                return;
            ticker.Stop();
            result = ok ? "Телефон получил данные" : server != null && server.Remaining == 0 ? "Время вышло" : "Передача прервана";
            action.Text = "Готово";
            action.Enabled = true;
            Invalidate();
        }

        /// <summary>
        /// Создать изображение QR-кода для обмена.
        /// </summary>
        /// <param name="text">Одноразовое приглашение RP1 или RP2.</param>
        /// <param name="size">Длина стороны в пикселях.</param>
        /// <returns>Изображение, освобождаемое при закрытии окна.</returns>
        internal static Bitmap MakeQr(string text, int size)
        {
            return new ZXing.BarcodeWriter
            {
                Format = ZXing.BarcodeFormat.QR_CODE,
                Options = new ZXing.QrCode.QrCodeEncodingOptions
                {
                    Width = size,
                    Height = size,
                    Margin = 4,
                    ErrorCorrection = ZXing.QrCode.Internal.ErrorCorrectionLevel.M
                }
            }.Write(text);
        }

        /// <summary>
        /// Параметры центрирования текста.
        /// </summary>
        const TextFormatFlags middle = Theme.Row | TextFormatFlags.HorizontalCenter;

        /// <summary>
        /// Нарисовать текущий шаг и оставшееся время обмена.
        /// </summary>
        /// <param name="eventArgs">Контекст и область перерисовки.</param>
        protected override void OnPaint(PaintEventArgs eventArgs)
        {
            base.OnPaint(eventArgs);
            var graphics = eventArgs.Graphics;
            Theme.Symbol(graphics, Glyph.Qr, Px(41), Px(35), Px(24), Theme.Mint);
            Theme.Write(graphics, Text, Area(64, 14, 420, 42), Theme.Text, 22 * scale, true);
            if (result != "")
            {
                Theme.Write(graphics, result, Area(18, 197, 530, 48), Theme.Text, 23 * scale, true, middle);
                Theme.Write(graphics, result.StartsWith("Телефон")
                    ? "Подтвердите импорт в приложении на Android."
                    : "Проверьте сеть и создайте новый QR-код на ПК.",
                    Area(18, 252, 530, 44), Theme.Soft, 15 * scale, false, middle);
                return;
            }
            if (code != "")
            {
                Theme.Write(graphics, "Сверьте цифры на обоих устройствах", Area(20, 133, 526, 40), Theme.Text, 19 * scale, true, middle);
                Theme.Write(graphics, code.Substring(0, 3) + "  " + code.Substring(3), Area(28, 180, 510, 94),
                    Theme.Mint, 50 * scale, true, middle);
                Theme.Write(graphics, "Если цифры различаются, закройте окно.",
                    Area(28, 287, 510, 30), Theme.Amber, 15 * scale, false, middle);
                Theme.Write(graphics, summary,
                    Area(28, 346, 510, 81), Theme.Soft, 15 * scale, false, Theme.Wrap | TextFormatFlags.HorizontalCenter);
            }
            else if (qr != null)
            {
                Theme.Write(graphics, "В приложении на Android нажмите «Сканировать QR».", Area(18, 70, 530, 38),
                    Theme.Soft, 15 * scale, false, middle);
                graphics.DrawImageUnscaled(qr, (ClientSize.Width - qr.Width) / 2, Px(117));
                Theme.Write(graphics, "Паролей в QR-коде нет. Не передавайте код другим.", Area(18, 430, 530, 30),
                    Theme.Soft, 14 * scale, false, middle);
            }
            if (server != null)
                Theme.Write(graphics, "Осталось  " + server.Remaining + " с", Area(28, 466, 510, 35), Theme.Mint, 15 * scale, true, middle);
        }
    }
}
