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
        /// Выбранная сеть.
        /// </summary>
        readonly ChoiceField network;

        /// <summary>
        /// Выбранные серверы.
        /// </summary>
        readonly ConnectionSelectionField profiles;

        /// <summary>
        /// Подписки, у которых есть адрес обновления. В привязки попадают только их названия.
        /// </summary>
        readonly SubscriptionRecord[] sources;

        /// <summary>
        /// Явные разрешения на передачу ссылок в пределах этого черновика.
        /// </summary>
        readonly HashSet<string> allowed = new();

        /// <summary>
        /// Дополнительные параметры и сводка разрешений на передачу ссылок.
        /// </summary>
        readonly TransferChecks options;

        /// <summary>
        /// Разрешение на перенос правил и лимитов.
        /// </summary>
        readonly ToggleField rules, limits;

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
            network = sheet.Add(new TransferNetwork(networks.Select(adapter => adapter.ToString()).ToArray()));
            profiles = sheet.Add(new ConnectionSelectionField("Подключения", data, data.Connections, []));
            rules = new ToggleField("Правила и маршруты", detail: "Включая исключения и общий маршрут");
            limits = new ToggleField("Настройки лимитов", detail: "Только для выбранных профилей, без истории расхода");
            sources = data.Subscriptions.Where(source => source.Url != null).ToArray();
            sheet.Heading("Включить в перенос");
            options = sheet.Add(new TransferChecks([rules, limits], sources.Length == 0 ? null : host.Command(ChooseLinks)));
            profiles.Changed = UpdateSelection;
            rules.Changed = UpdateSelection;
            sheet.Submit = Review;
            UpdateSelection();
        }

        /// <summary>
        /// Посчитать выбранные подключения по источникам, независимо от фильтра списка.
        /// </summary>
        /// <returns>Число выбранных серверов каждой подписки.</returns>
        Dictionary<string, int> SourceCounts()
        {
            var ids = profiles.Values.ToHashSet();
            return settings.Connections.Where(server => server.Source != null && ids.Contains(server.Id))
                .GroupBy(server => server.Source).ToDictionary(group => group.Key, group => group.Count());
        }

        /// <summary>
        /// Отозвать разрешение после снятия последней отметки источника. Повторный выбор его не восстанавливает.
        /// </summary>
        void UpdateSelection()
        {
            if (allowed.Count > 0)
                allowed.IntersectWith(SourceCounts().Keys);
            options.LinkStatus = allowed.Count switch
            {
                0 => "Не передавать",
                1 => sources.First(source => allowed.Contains(source.Id)).Name,
                _ => "Выбрано · " + allowed.Count
            };
            bool withProfiles = profiles.SelectedCount > 0;
            sheet.CanApply = withProfiles || rules.Value;
            sheet.FooterHint = withProfiles ? "Профили передаются с паролями. Сам QR-код паролей не содержит."
                : rules.Value ? "Будут переданы только правила и маршруты."
                : "Выберите подключения или отметьте «Правила и маршруты».";
        }

        /// <summary>
        /// Открыть независимый черновик согласий. Для каждой ссылки нужен хотя бы один выбранный сервер.
        /// </summary>
        /// <returns>Применение отмеченных разрешений или возврат без изменений.</returns>
        async Task ChooseLinks()
        {
            var counts = SourceCounts();
            var links = new SheetViewModel("Ссылки на подписки", "Готово", true);
            links.Note("Выберите, какие подписки телефон сможет обновлять самостоятельно.");
            var fields = sources.ToDictionary(source => source.Id, source =>
            {
                int count = counts.GetValueOrDefault(source.Id);
                string detail = count > 0 ? "Серверов выбрано · " + count : "Сначала выберите сервер из этой подписки";
                return new ToggleField(source.Name, allowed.Contains(source.Id), detail) { Enabled = count > 0 };
            });
            var choices = new TransferChecks(fields.Values.ToArray());
            var warning = new HintItem("По ссылке телефон сможет получить все серверы подписки, включая те, которые вы не отметили.", true);
            bool searchable = fields.Count > 5;
            if (searchable)
            {
                links.Add(warning);
                var query = links.Add(new TextField("Поиск по названию подписки"));
                query.Changed = () => choices.Choices = fields.Values.Where(field =>
                    field.Label.Contains(query.Value.Trim(), StringComparison.OrdinalIgnoreCase)).ToArray();
            }
            links.Add(choices);
            if (!searchable) links.Add(warning);
            if (!await host.Open(links)) return;
            allowed.Clear();
            foreach (var (id, field) in fields)
                if (field.Enabled && field.Value)
                    allowed.Add(id);
            UpdateSelection();
        }

        /// <summary>
        /// В явном виде перечислить данные из того же пакета, который проверяет модель обмена.
        /// </summary>
        /// <returns>Разрешение показать одноразовый QR.</returns>
        private async Task<bool> Review()
        {
            var choice = new TransferSelection(settings, profiles.Values, extended: true, rules.Value, allowed, limits.Value);
            var bundle = choice.ExtendedBundle(settings);
            var preview = new SheetViewModel("Состав переноса", "Показать QR", true) { CancelLabel = "Назад" };
            preview.Note(networks[network.Index].ToString());
            var data = bundle.Settings;
            var approvedSources = data.Subscriptions.Where(source => source.Url != null).Select(source => source.Name).ToArray();
            var limited = data.Limits.Select(limit => limit.Profile).ToHashSet();
            var names = data.Connections.Where(server => limited.Contains(server.Id)).Select(server => server.Name);
            string limitText = limited.Count switch
            {
                0 => limits.Value ? "Нет для выбранных профилей" : "Не передавать",
                <= 3 => string.Join(", ", names) + " · без истории",
                _ => "Профилей · " + limited.Count + ", без истории"
            };
            preview.Add(new TransferReview(profiles.Chosen,
            [
                new FactItem("Правила и маршруты", bundle.Rules ? string.Join(", ", data.AllGroups.Select(group => group.Name)) : "Не передавать"),
                new FactItem("Лимиты", limitText),
                new FactItem("Ссылки на подписки", approvedSources.Length == 0 ? "Не передавать" : string.Join(", ", approvedSources))
            ]));
            if (approvedSources.Length > 0)
                preview.Add(new HintItem("Ссылки дают доступ ко всем серверам выбранных подписок.", true));
            if (bundle.Missing.Length > 0)
                preview.Add(new HintItem("В перенос не входят " + string.Join(", ", bundle.Missing.Select(item => "«" + item.Name + "»")) +
                    ". На телефоне выберите замену или остановите связанные маршруты.", true));
            preview.Add(new HintItem("Перед отправкой сверьте шестизначный код на обоих устройствах."));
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
            var panel = new SheetViewModel("Перенос на Android", "Подготовка…")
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
    }
}
