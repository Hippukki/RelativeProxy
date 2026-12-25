// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <summary>
    /// Окно передачи выбранных профилей и правил на телефон.
    /// </summary>
    internal sealed class PairWindow : AppWindow
    {
        /// <summary>
        /// Доступные профили.
        /// </summary>
        readonly ProfileSlot[] slots;

        /// <summary>
        /// План для передачи при наличии.
        /// </summary>
        readonly TrafficPlan plan;

        /// <summary>
        /// Номера выбранных профилей.
        /// </summary>
        readonly HashSet<int> chosen = new HashSet<int>();

        /// <summary>
        /// Кнопки выбора профилей текущей страницы.
        /// </summary>
        readonly AppButton[] rows = new AppButton[4];

        /// <summary>
        /// Кнопка следующей страницы.
        /// </summary>
        readonly AppButton next;

        /// <summary>
        /// Кнопка предыдущей страницы.
        /// </summary>
        readonly AppButton prev;

        /// <summary>
        /// Переключатель передачи маршрутов.
        /// </summary>
        readonly AppButton include;

        /// <summary>
        /// Кнопка текущего шага обмена.
        /// </summary>
        readonly AppButton action;

        /// <summary>
        /// Кнопка выбора локальной сети.
        /// </summary>
        readonly AppButton net;

        /// <summary>
        /// Сети для связи с телефоном.
        /// </summary>
        readonly PairNetwork[] networks;

        /// <summary>
        /// Таймер обновления обратного отсчёта.
        /// </summary>
        readonly Timer ticker = new Timer { Interval = 300 };

        /// <summary>
        /// Индекс страницы списка.
        /// </summary>
        int page;

        /// <summary>
        /// Индекс выбранной сети.
        /// </summary>
        int adapter;

        /// <summary>
        /// Признак включения правил в пакет.
        /// </summary>
        bool rules;

        /// <summary>
        /// Признак перехода от выбора к обмену.
        /// </summary>
        bool started;

        /// <summary>
        /// Сервер текущего обмена.
        /// </summary>
        PairServer server;

        /// <summary>
        /// Изображение одноразового кода.
        /// </summary>
        Bitmap qr;

        /// <summary>
        /// Цифры для сверки на двух устройствах.
        /// </summary>
        string code = "";

        /// <summary>
        /// Пояснение к завершению передачи.
        /// </summary>
        string result = "";

        /// <summary>
        /// Подготовить выбор данных для телефона.
        /// </summary>
        /// <param name="entries">Сохранённые профили.</param>
        /// <param name="selected">Изначально выбранный профиль.</param>
        /// <param name="routes">Доступные для передачи правила.</param>
        public PairWindow(ProfileSlot[] entries, ProfileSlot selected, TrafficPlan routes) : base(566, 605)
        {
            Text = "Связать устройство";
            StartPosition = FormStartPosition.CenterParent;
            slots = entries;
            plan = routes;
            if (selected != null)
                chosen.Add(selected.Id);
            rules = plan != null && (plan.Split || entries.Length == 0);
            try
            {
                networks = PairNetwork.List();
            }
            catch { networks = new PairNetwork[0]; }
            CancelButton = ButtonAt("", 510, 14, 38, 38, Close, Surface.Close, Glyph.Close);
            for (int i = 0; i < rows.Length; i++)
            {
                int row = i;
                rows[i] = ButtonAt("", 28, 119 + i * 44, 510, 39, () => Toggle(row), Surface.Secondary, Glyph.Server, 14);
            }
            prev = ButtonAt("Назад", 28, 300, 103, 34, () =>
            {
                page--;
                RefreshList();
            }, Surface.Bare, Glyph.Left, 13);
            next = ButtonAt("Далее", 434, 300, 104, 34, () =>
            {
                page++;
                RefreshList();
            }, Surface.Bare, Glyph.Right, 13);
            include = ButtonAt("", 28, 345, 510, 42, () =>
            {
                rules = !rules;
                RefreshList();
            }, Surface.Choice, Glyph.Routes, 14);
            net = ButtonAt("", 28, 429, 510, 42, () =>
            {
                adapter = (adapter + 1) % networks.Length;
                RefreshList();
            },
                Surface.Secondary, Glyph.Signal, 14);
            ButtonAt("Закрыть", 28, 529, 152, 50, Close, Surface.Secondary);
            action = ButtonAt("Показать QR", 193, 529, 345, 50, Advance, Surface.Main, Glyph.Right, 15);
            ticker.Tick += (s, e) => Invalidate();
            FormClosed += (s, e) =>
            {
                ticker.Dispose();
                server?.Dispose();
                qr?.Dispose();
            };
            RefreshList();
        }

        /// <summary>
        /// Изменить выбор профиля.
        /// </summary>
        /// <param name="i">Номер строки текущей страницы.</param>
        void Toggle(int i)
        {
            int id = slots[page * rows.Length + i].Id;
            if (!chosen.Add(id))
                chosen.Remove(id);
            RefreshList();
        }

        /// <summary>
        /// Обновить страницу профилей и доступность передачи.
        /// </summary>
        void RefreshList()
        {
            int start = page * rows.Length;
            for (int i = 0; i < rows.Length; i++)
            {
                var slot = slots.ElementAtOrDefault(start + i);
                rows[i].Visible = !started && slot != null;
                if (slot == null)
                    continue;
                bool on = chosen.Contains(slot.Id);
                rows[i].Text = slot.Name;
                rows[i].Style = on ? Surface.ChoiceOn : Surface.Choice;
                rows[i].IconGlyph = on ? Glyph.Done : Glyph.Plus;
            }
            next.Visible = prev.Visible = include.Visible = net.Visible = !started;
            next.Enabled = start + rows.Length < slots.Length;
            prev.Enabled = page > 0;
            include.Text = plan == null ? "Маршруты недоступны" : "Передать правила маршрутизации  ·  " + plan.Items.Count;
            include.Enabled = plan != null;
            include.Style = rules ? Surface.ChoiceOn : Surface.Choice;
            include.IconGlyph = rules ? Glyph.Done : Glyph.Plus;
            net.Text = networks.Length == 0 ? "Нет локального IPv4. Подключитесь к Wi-Fi." : networks[adapter].ToString();
            net.Enabled = networks.Length > 1;
            action.Enabled = !started && (rules || chosen.Count > 0) && networks.Length > 0;
            Invalidate();
        }

        /// <summary>
        /// Показать QR-код, подтвердить передачу или закрыть окно.
        /// </summary>
        async void Advance()
        {
            if (started)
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
                return;
            }
            started = true;
            RefreshList();
            var export = slots.Where(s => chosen.Contains(s.Id)).ToArray();
            var routes = rules ? plan : null;
            // Пароли читаются только после подтверждения на компьютере.
            byte[] BuildPacket()
            {
                var snapshot = UserSettings.Load();
                return TransferPacket.Encode(export.Select(slot =>
                    new KeyValuePair<string, Profile>(slot.Name,
                        snapshot.Connections.Single(c => c.Slot == slot.Id).Server.Proxy())), routes);
            }

            var lan = networks[adapter];
            action.Text = "Подготовка…";
            bool ok = false;
            try
            {
                server = await Task.Run(() => new PairServer(lan));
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
                })), BuildPacket));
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
        /// <param name="text">Строка приглашения RP1.</param>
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
        /// <param name="e">Контекст и область перерисовки.</param>
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            Theme.Symbol(g, Glyph.Signal, Px(41), Px(35), Px(24), Theme.Mint);
            Theme.Write(g, Text, Area(64, 14, 420, 42), Theme.Text, 22 * scale, true);
            if (!started)
            {
                Theme.Write(g, "Подключите телефон и ПК к одной частной сети.", Area(28, 60, 510, 25), Theme.Soft, 14 * scale);
                Theme.Write(g, slots.Length == 0 ? "Нет сохранённых профилей" : "Отметьте профили для Android",
                    Area(28, 88, 510, 25), Theme.Text, 15 * scale, true);
                Theme.Write(g, "Выбрано  ·  " + chosen.Count + " из " + slots.Length, Area(140, 300, 286, 34),
                    Theme.Soft, 14 * scale, false, middle);
                Theme.Write(g, networks.Length > 1 ? "Сеть ПК  ·  нажмите для выбора" : "Сеть ПК",
                    Area(28, 396, 510, 26), Theme.Soft, 14 * scale);
                Theme.Write(g, "Пароли передаются по TLS после подтверждения кода.", Area(28, 480, 510, 30), Theme.Hint, 14 * scale);
                return;
            }
            if (result != "")
            {
                Theme.Write(g, result, Area(18, 197, 530, 48), Theme.Text, 23 * scale, true, middle);
                Theme.Write(g, result.StartsWith("Телефон") ? "Подтвердите импорт в приложении на Android." : "Проверьте сеть и создайте новый QR-код на ПК.",
                    Area(18, 252, 530, 44), Theme.Soft, 15 * scale, false, middle);
                return;
            }
            if (code != "")
            {
                Theme.Write(g, "Сверьте цифры на обоих устройствах", Area(20, 133, 526, 40), Theme.Text, 19 * scale, true, middle);
                Theme.Write(g, code.Substring(0, 3) + "  " + code.Substring(3), Area(28, 180, 510, 94),
                    Theme.Mint, 50 * scale, true, middle);
                Theme.Write(g, "Если цифры различаются, закройте окно.", Area(28, 287, 510, 30), Theme.Amber, 15 * scale, false, middle);
                Theme.Write(g, "Профилей с паролями  ·  " + chosen.Count + (rules ? "       С правилами" : "       Без правил"),
                    Area(28, 346, 510, 36), Theme.Soft, 15 * scale, false, middle);
            }
            else if (qr != null)
            {
                Theme.Write(g, "В приложении на Android нажмите «Сканировать QR».", Area(18, 70, 530, 38),
                    Theme.Soft, 15 * scale, false, middle);
                g.DrawImageUnscaled(qr, (ClientSize.Width - qr.Width) / 2, Px(117));
                Theme.Write(g, "Паролей в QR-коде нет. Не передавайте код другим.", Area(18, 430, 530, 30),
                    Theme.Soft, 14 * scale, false, middle);
            }
            if (server != null)
                Theme.Write(g, "Осталось  " + server.Remaining + " с", Area(28, 466, 510, 35), Theme.Mint, 15 * scale, true, middle);
        }
    }
}
