// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace RelativeProxy
{
    /// <summary>
    /// QR передаётся только в шаблон изображения и не сохраняется на диск.
    /// </summary>
    internal sealed record PairImage(BitmapSource Image);

    /// <summary>
    /// Выбор данных, сверка состава и одноразовый сеанс обмена с Android.
    /// </summary>
    internal sealed class TransferEditor
    {
        /// <summary>
        /// Родительские панели.
        /// </summary>
        readonly SheetHost host;

        /// <summary>
        /// Проверенная ревизия для выбора.
        /// </summary>
        readonly ClientSettings settings;

        /// <summary>
        /// Интерфейсы частных сетей при открытии формы.
        /// </summary>
        readonly PairNetwork[] networks;

        /// <summary>
        /// Панель выбора данных.
        /// </summary>
        readonly SheetViewModel sheet = new("Перенос на Android", "Проверить состав", true);

        /// <summary>
        /// Версия формата обмена.
        /// </summary>
        readonly ChoiceField protocol;

        /// <summary>
        /// Выбранная сеть.
        /// </summary>
        readonly ChoiceField network;

        /// <summary>
        /// Выбранные серверы.
        /// </summary>
        readonly SelectionField profiles;

        /// <summary>
        /// Отдельное согласие на передачу ссылок.
        /// </summary>
        readonly SelectionField links;

        /// <summary>
        /// Разрешение на перенос правил и лимитов.
        /// </summary>
        readonly ToggleField rules, limits;

        /// <summary>
        /// Ограничения выбранного формата.
        /// </summary>
        readonly NoteItem note;

        /// <summary>
        /// Состав после подтверждения пользователем.
        /// </summary>
        TransferSelection approved;

        /// <summary>
        /// Открыть список, не запуская сервер до подтверждения.
        /// </summary>
        /// <param name="owner">Панели приложения.</param>
        /// <param name="data">Снимок настроек.</param>
        /// <param name="available">Список частных сетей.</param>
        public TransferEditor(SheetHost owner, ClientSettings data, PairNetwork[] available)
        {
            host = owner;
            settings = data;
            networks = available;
            protocol = sheet.Add(new ChoiceField("Версия приложения на телефоне", [
                "Текущая · RP2 с группами и подписками", "Прежняя · RP1 только с совместимыми данными",
                "RP2 до V2Fly · без наборов и правил"]));
            network = sheet.Add(new ChoiceField("Частная сеть компьютера", networks.Select(adapter => adapter.ToString()).ToArray()));
            var choices = data.Connections.Select(server => KeyValuePair.Create(server.Id, RouteText.Profile(data, server)));
            profiles = sheet.Add(new SelectionField("Выберите подключения · поиск по названию", choices,
                data.Active == null ? [] : [data.ActiveId]));
            rules = sheet.Add(new ToggleField("Включить правила, исключения и общий маршрут"));
            limits = sheet.Add(new ToggleField("Передать настройки лимитов без истории расхода"));
            var sources = data.Subscriptions.Where(source => source.Url != null)
                .Select(source => KeyValuePair.Create(source.Id, source.Name)).ToArray();
            if (sources.Length > 0) links = sheet.Add(new SelectionField("Отдельно разрешить передачу ссылок подписок", sources, []));
            sheet.Note("Пароли выбранных серверов нужны для входа. Без ссылки на подписку телефон получит только выбранные узлы. " +
                "Со ссылкой он сможет запросить у поставщика весь список.", "Gold");
            note = sheet.Note("", "Gold");
            protocol.Changed = UpdateProtocol;
            UpdateProtocol();
            sheet.Submit = Review;
        }

        /// <summary>
        /// Показать ограничения прежнего телефона и исключить недоступные действия.
        /// </summary>
        void UpdateProtocol()
        {
            bool legacy = protocol.Index == 1;
            limits.Enabled = !legacy;
            rules.Enabled = protocol.Index != 2 && (!legacy || TransferSelection.SupportsLegacyRules(settings));
            if (!limits.Enabled)
                limits.Value = false;
            if (!rules.Enabled)
                rules.Value = false;

            note.Text = legacy
                ? "RP1 передаёт только ручные HTTP/HTTPS-профили. Снимите отметки у остальных. " +
                    "Подписки, лимиты и выбор активного профиля останутся на компьютере."
                : "После получения можно сопоставить программы и отсутствующие профили. Настройки устройств независимы.";
            if (!rules.Enabled)
                note.Text += " Эта версия телефона не поддерживает текущие группы. Правила передаваться не будут.";
        }

        /// <summary>
        /// В явном виде перечислить передаваемые данные.
        /// </summary>
        /// <returns>Разрешение показать одноразовый QR.</returns>
        private async Task<bool> Review()
        {
            var choice = new TransferSelection(settings, profiles.Values, protocol.Index != 1,
                rules.Value, links?.Values ?? [], limits.Value);
            var preview = new SheetViewModel("Состав переноса", "Показать QR", true);
            preview.Heading((choice.Extended ? "RP2" : "RP1") + " · " + choice.Summary);
            preview.Note(string.Join("\n", choice.Selected(settings).Select(server => RouteText.Profile(settings, server))));
            if (protocol.Index == 2)
                preview.Note("Телефон получит подключения без правил. Группы и исключения телефона не изменятся.", "Gold");
            if (choice.Rules && settings.Catalog != null)
                preview.Note("Для закреплённых адресов нужен Android с поддержкой V2Fly. На старом телефоне выберите RP2 без правил.", "Gold");
            if (choice.Rules) preview.Note("Правила · " + string.Join(", ", settings.AllGroups.Select(group => group.Name)));
            if (choice.Extended) DescribeExtended(preview, choice.ExtendedBundle(settings));
            else preview.Note(note.Text, "Gold");
            preview.Note("Подтверждайте передачу только после сверки кода на обоих устройствах.");
            if (!await host.Open(preview)) return false;
            approved = choice;
            return true;
        }

        /// <summary>
        /// Создать сеанс с повторной проверкой ревизии в момент передачи.
        /// </summary>
        /// <param name="reload">Получить текущий снимок перед отправкой.</param>
        /// <returns>Окончание или отмена обмена.</returns>
        public async Task Show(Func<ClientSettings> reload)
        {
            if (!await host.Open(sheet)) return;
            var panel = new SheetViewModel(approved.Extended ? "Перенос на Android · RP2" : "Совместимый перенос · RP1", "Подготовка…")
                { CanApply = false };
            var dispatcher = Dispatcher.CurrentDispatcher;
            var result = host.Open(panel);
            PairServer server;
            var selected = networks[network.Index];
            try { server = await Task.Run(() => new PairServer(selected, approved.Extended)); }
            catch (Exception)
            {
                if (panel.Closed) return;
                host.Close(panel);
                throw new DisplayError("Не удалось начать передачу. Проверьте выбранную частную сеть и повторите.");
            }
            panel.Closing += server.Dispose;
            if (panel.Closed) server.Dispose();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            var countdown = new NoteItem("", "Mint");
            timer.Tick += (_, _) => countdown.Text = "Осталось " + server.Remaining + " с";
            bool finished = false;
            void Code(string value)
            {
                if (finished || panel.Closed || server.Remaining == 0) return;
                panel.Items.Clear();
                panel.Heading("Сверьте цифры на обоих устройствах");
                panel.Heading(value[..3] + "  " + value[3..]);
                panel.Note("Если цифры различаются, закройте панель.", "Gold");
                panel.Note(approved.Summary);
                panel.Add(countdown);
                panel.Apply = "Код совпадает, передать";
                panel.CanApply = true;
                panel.Submit = () =>
                {
                    panel.CanApply = false;
                    panel.Apply = "Передача…";
                    server.Allow();
                    return Task.FromResult(false);
                };
            }
            var transfer = Task.Run(() => server.Serve(value => dispatcher.InvokeAsync(() => Code(value)),
                () => approved.Encode(reload())));
            bool ok;
            try
            {
                if (!panel.Closed)
                {
                    panel.Note("В приложении на Android нажмите «Сканировать QR».");
                    panel.Add(new PairImage(MakeQr(server.Qr)));
                    panel.Note("Паролей в QR-коде нет. Не передавайте код другим.");
                    panel.Add(countdown);
                    panel.Apply = "Жду сканирования";
                    timer.Start();
                }
                ok = await transfer;
            }
            finally
            {
                finished = true;
                timer.Stop();
                server.Dispose();
            }
            if (panel.Closed) return;
            panel.Items.Clear();
            panel.Heading(ok ? "Телефон получил данные" : server.Remaining == 0 ? "Время вышло" : "Передача прервана");
            panel.Note(ok ? "Подтвердите импорт в приложении на Android." : "Проверьте сеть и создайте новый QR-код на ПК.");
            panel.Submit = null;
            panel.Apply = "Готово";
            panel.CanApply = true;
            await result;
        }

        /// <summary>
        /// Сформировать QR с полями и без зависимости от GDI.
        /// </summary>
        /// <param name="text">Билет одноразового сервера.</param>
        /// <returns>Неизменяемый растр для WPF.</returns>
        internal static BitmapSource MakeQr(string text)
        {
            var pixels = new ZXing.BarcodeWriterPixelData
            {
                Format = ZXing.BarcodeFormat.QR_CODE,
                Options = new ZXing.QrCode.QrCodeEncodingOptions
                {
                    Width = 604, Height = 604, Margin = 4,
                    ErrorCorrection = ZXing.QrCode.Internal.ErrorCorrectionLevel.M
                }
            }.Write(text);
            var image = BitmapSource.Create(pixels.Width, pixels.Height, 192, 192, PixelFormats.Bgra32, null,
                pixels.Pixels, pixels.Width * 4);
            image.Freeze();
            return image;
        }

        /// <summary>
        /// Указать пропущенные выходы и источники, для которых телефон получит доступ к обновлению.
        /// </summary>
        /// <param name="preview">Область предпросмотра.</param>
        /// <param name="bundle">Данные расширенной версии после проверки разрешений.</param>
        static void DescribeExtended(SheetViewModel preview, TransferBundle bundle)
        {
            if (bundle.Settings.Limits.Count > 0)
                preview.Note("Лимитов без истории · " + bundle.Settings.Limits.Count);
            if (bundle.Missing.Length > 0)
                preview.Note("Потребуют сопоставления · " + string.Join(", ", bundle.Missing.Select(item => item.Name)), "Gold");
            var sources = bundle.Settings.Subscriptions.Where(source => source.Url != null).Select(source => source.Name).ToArray();
            if (sources.Length > 0)
                preview.Note("Будут переданы ссылки обновления · " + string.Join(", ", sources), "Gold");
        }
    }
}
