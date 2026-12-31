// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.Input;

namespace RelativeProxy;

/// <summary>
/// Служебные команды панели навигации и настроек.
/// </summary>
internal sealed partial class MainViewModel
{
    /// <summary>
    /// Настройки запуска применяются только после подтверждения.
    /// </summary>
    /// <returns>Закрытие панели.</returns>
    [RelayCommand]
    internal async Task Preferences()
    {
        bool? auto = null;
        try
        { auto = WindowsStartup.Auto; }
        catch (Exception) { journal.Add(EventId.SettingsUnavailable); }
        var sheet = new SheetViewModel("Настройки") { ShowCancel = false };
        var startup = sheet.Add(new ToggleField("Запускать вместе с Windows", auto == true,
            auto.HasValue ? "Открывать в трее без подключения" : "Windows не предоставила доступ к автозапуску.")
        { Enabled = auto.HasValue });
        sheet.Add(Sheets.Action("Защита при обрыве", "ShieldCheck", GuardInfo, "Фильтры и восстановление сети"));
        if (Local.HasHttpConfirmations)
        {
            ActionItem reset = null;
            reset = Sheets.Action("Вернуть предупреждения HTTP", "RotateCcw", async () =>
            {
                await Local.ResetHttpConfirmations();
                if (sheet.Closed) return;
                sheet.Items.Remove(reset);
                Sheets.Notify("Предупреждения HTTP включены");
            }, "Снова спрашивать перед подключением и проверкой всех HTTP-прокси на этом ПК");
            sheet.Add(reset);
        }
        sheet.Add(Sheets.Action("Регион Chrome", "Globe", Chrome, region.Title, "Sky"));
        if (Settings != null)
            sheet.Add(Sheets.Action("Перенос на Android", "QrCode", Transfer, "Подключения и правила", "Sky"));
        sheet.Add(Sheets.Action("Журнал", "ScrollText", ShowJournal, "События и экспорт"));
        if (Settings != null)
            sheet.Add(Sheets.Action("Каталог сервисов", "Library", ShowCatalog, "Обновления V2Fly"));
        sheet.Add(Sheets.Action("О приложении", "Info", About, "Версия и лицензия", "Sky"));
        sheet.Add(Sheets.Action("Сбросить все данные", "Trash2", ResetDesktop,
            "Удалить профили, правила и историю на этом ПК", "Rose"));
        sheet.Submit = () =>
        {
            if (auto.HasValue && auto.Value != startup.Value)
            {
                try
                { WindowsStartup.Auto = startup.Value; }
                catch (Exception)
                {
                    journal.Add(EventId.SettingsUnavailable);
                    throw new DisplayError("Не удалось изменить настройку автозапуска.");
                }
                Sheets.Notify("Настройки сохранены");
            }
            return Task.FromResult(true);
        };
        await Sheets.Open(sheet);
    }

    /// <summary>
    /// Показать версию и условия распространения без выхода из настроек.
    /// </summary>
    /// <returns>Возврат к настройкам.</returns>
    private Task About()
    {
        var dialog = new SheetViewModel(Program.Title, "Понятно") { IsDialog = true, ShowCancel = false };
        dialog.Add(new FactItem("Версия", typeof(MainViewModel).Assembly.GetName().Version.ToString(3)));
        dialog.Add(new FactItem("Лицензия", "GPL-3.0-or-later"));
        dialog.Note("Условия распространения и сведения о сторонних компонентах приведены в LICENSE, NOTICE.txt и THIRD_PARTY.txt.");
        dialog.Note("Copyright © 2026 Hippukki");
        return Sheets.Open(dialog);
    }

    /// <summary>
    /// Разрешение на очистку хранилищ после завершения клиента.
    /// </summary>
    internal bool ResetOnExit { get; private set; }

    /// <summary>
    /// Подтвердить локальный сброс отдельно от отключения туннеля и восстановления защиты.
    /// </summary>
    /// <returns>Закрытие подтверждения или запрос на выход.</returns>
    internal async Task ResetDesktop()
    {
        void CheckIdle()
        {
            if (Connection.NeedsRecovery)
                throw new DisplayError("Сначала восстановите сеть в разделе «Защита при обрыве».");
            if (Connection.Busy)
                throw new DisplayError("Сначала отключите туннель и дождитесь завершения сеанса.");
            if (Saving || refreshing || checkingCatalog || Catalog.Busy)
                throw new DisplayError("Дождитесь сохранения или обновления данных и повторите сброс.");
        }

        CheckIdle();
        var confirmation = new SheetViewModel("Сбросить все данные?", "Удалить и выйти") { CanApply = false };
        confirmation.Note("Сброс затронет установленную и переносную версии для вашей учётной записи Windows.", "Text");
        confirmation.Heading("Что удалится");
        confirmation.Note("Профили и пароли Desktop, подписки, правила, лимиты, история трафика, журнал и загруженный каталог. Автозапуск и связь с Chrome отключатся.");
        confirmation.Heading("Что сохранится");
        confirmation.Note("Данные расширения и телефона, экспортированные файлы и подписки у провайдера.");
        confirmation.Heading("Привязка устройства");
        confirmation.Note("Если ПК привязан к подписке, провайдер может посчитать его новым устройством и занять ещё одно место.", "Gold");
        confirmation.Note("Приложение закроется. При следующем запуске его можно настроить заново.");
        var consent = confirmation.Add(new ToggleField("Понимаю, что отменить удаление нельзя"));
        consent.Changed = () => confirmation.CanApply = consent.Value;
        if (!await Sheets.Open(confirmation) || !consent.Value || disposed) return;
        CheckIdle();
        ResetOnExit = true;
        ExitReady?.Invoke();
    }

    /// <summary>
    /// Разъяснить действие фильтров и открыть восстановление при остановленном туннеле.
    /// </summary>
    /// <returns>Закрытие пояснения или окончание восстановления.</returns>
    [RelayCommand]
    internal async Task GuardInfo()
    {
        var sheet = new SheetViewModel("Защита сети", "Понятно") { ShowCancel = false };
        sheet.Add(new FactItem("Защита при обрыве", GuardCaption));
        sheet.Heading("Если сервер недоступен");
        sheet.Note("Клиент проверит разрешённые для группы выходы в заданном порядке. Если доступных вариантов нет, передача остановится.");
        sheet.Heading("При ручном отключении");
        sheet.Note("Блокировка снимется. Приложения смогут использовать обычную сеть Windows.");
        sheet.Heading("Ограничения");
        sheet.Note("При прямом подключении сайты видят ваш обычный IP. HTTP- и HTTPS-прокси не передают UDP.");
        sheet.Heading("После сбоя");
        sheet.Note("Блокировка может сохраниться. После перезагрузки подключитесь заново.");
        if (Connection.Busy)
            sheet.Note("Перед восстановлением сети отключите туннель.", "Gold");
        else
            sheet.Add(Sheets.Action("Восстановить сеть", "Undo2", async () =>
        {
            Sheets.Close(sheet);
            await Restore();
        }, "Снять блокировку после сбоя. Потребуются права администратора.", "Gold"));
        await Sheets.Open(sheet);
    }

    /// <summary>
    /// Показать состояние связи с расширением и настройки регистрации.
    /// </summary>
    /// <returns>Закрытие панели Chrome.</returns>
    [RelayCommand]
    internal async Task Chrome()
    {
        var sheet = new SheetViewModel("Регион Chrome", "Готово") { ShowCancel = false };
        sheet.Note("Язык, часовой пояс и геолокация по IP выхода.");
        var title = sheet.Add(new NoteItem(region.Title, "Mint", true));
        var detail = sheet.Note(region.Detail);
        sheet.Heading("Первая настройка");
        Task Copy(string value, string success)
        {
            try
            {
                Clipboard.SetText(value);
                sheet.Error = null;
                Sheets.Notify(success);
            }
            catch (Exception) { sheet.Error = "Буфер обмена занят. Повторите копирование."; }
            return Task.CompletedTask;
        }
        sheet.Add(Sheets.Action("Откройте chrome://extensions", "Copy",
            () => Copy("chrome://extensions", "Адрес скопирован"), "Скопировать адрес. Включите «Режим разработчика»."));
        sheet.Add(Sheets.Action("Загрузите расширение из папки", "FolderOpen",
            () => Copy(ChromeRegion.Extension, "Путь скопирован"), "Скопировать путь к папке extension рядом с клиентом."));
        sheet.Note("Выберите «С Desktop» в расширении. Подключитесь на ПК и обновите вкладки.");
        void Update()
        {
            title.Text = region.Title;
            detail.Text = region.Detail;
            ChromeTone = title.Tone = region.Ready ? "Mint" : region.Connected ? "Sky" : "Muted";
        }
        int toggleIndex = sheet.Items.Count;
        ActionItem Toggle() => Sheets.Action(region.Enabled ? "Отключить связь с Chrome" : "Включить связь с Chrome",
            "Globe", async () =>
            {
                bool add = !region.Enabled;
                if (add && !await ConfirmChrome())
                    return;
                try
                { region.SetEnabled(add); }
                catch (Exception)
                {
                    throw new DisplayError("Проверьте, что рядом с программой есть папки bridge и extension, а настройки Chrome доступны для записи.");
                }
                Update();
                sheet.Items[toggleIndex] = Toggle();
            });
        sheet.Add(Toggle());
        sheet.Heading("Если возникает ошибка HTTP/3");
        sheet.Note("Полностью закройте Chrome. Кнопка ниже отключит QUIC для всех сайтов до выхода из браузера.");
        sheet.Add(Sheets.Action("Запустить Chrome без QUIC", "Globe", () =>
        {
            ChromeLauncher.StartWithoutQuic();
            return Task.CompletedTask;
        }, tone: "Sky"));
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        timer.Tick += (_, _) => Update();
        timer.Start();
        sheet.Closing += timer.Stop;
        await Sheets.Open(sheet);
    }

    /// <summary>
    /// До регистрации связи явно назвать получателей данных.
    /// </summary>
    /// <returns>Согласие на включение связи с расширением.</returns>
    private Task<bool> ConfirmChrome()
    {
        var dialog = new SheetViewModel("Связать Desktop и Chrome?", "Включить связь") { IsDialog = true };
        dialog.Note("Desktop зарегистрирует модуль связи для текущего пользователя Windows. Связь можно отключить здесь.", "Text");
        dialog.Heading("Что получит GeoJS");
        dialog.Note("Когда туннель работает и расширение связано с Desktop, GeoJS получает IP всех прокси и VPN, которые использует браузер.", "Gold");
        dialog.Heading("Что получит Chrome");
        dialog.Note("Названия групп, правила сайтов, регион и примерные координаты. Сайтам потребуется разрешение на геолокацию.");
        return Sheets.Open(dialog);
    }

    /// <summary>
    /// Запрос к оболочке на открытие единственного окна журнала.
    /// </summary>
    internal event Action<Journal, string> JournalRequested;

    /// <summary>
    /// Открыть журнал по Ctrl+L или с боковой панели.
    /// </summary>
    [RelayCommand]
    private void Logs() => JournalRequested?.Invoke(journal, null);

    /// <summary>
    /// Показать тот же журнал из настроек и редакторов.
    /// </summary>
    /// <returns>Запрос передан оболочке.</returns>
    internal Task ShowJournal()
    {
        Logs();
        return Task.CompletedTask;
    }

    /// <summary>
    /// Передать в журнал актуальное сообщение, не теряя страницу обзора.
    /// </summary>
    internal void ShowIssue() => JournalRequested?.Invoke(journal, Detail);

    /// <summary>
    /// Открыть выбор данных для переноса на Android.
    /// </summary>
    /// <returns>Завершение передачи или отмена.</returns>
    [RelayCommand]
    internal async Task Transfer()
    {
        if (Settings == null)
            return;
        try
        {
            var networks = PairNetwork.List();
            if (networks.Length == 0)
                throw new DisplayError("Нет частной сети IPv4. Подключите телефон и компьютер к одной сети Wi-Fi.");
            await new TransferEditor(Sheets, Settings, networks).Show(store.Load);
        }
        catch (Exception ex) { Warn(DisplayError.SafeMessage(ex)); }
    }
}
