// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace RelativeProxy;

/// <summary>
/// Проверка выпусков, обновление справочника поиска и независимая смена назначений.
/// </summary>
internal sealed class CatalogEditor(MainViewModel client, RoutesViewModel routes)
{
    /// <summary>
    /// Контекст текущего просмотра.
    /// </summary>
    private readonly SheetViewModel sheet = new("Каталог сервисов", "Закрыть", true) { ShowCancel = false };

    /// <summary>
    /// Хранилище выпусков отдельно от выбранных правил.
    /// </summary>
    private readonly CatalogStore store = client.Catalog;

    /// <summary>
    /// Ревизия, с которой сравнивается выпуск.
    /// </summary>
    private readonly ClientSettings saved = client.Settings;

    /// <summary>
    /// Открытые формы.
    /// </summary>
    private SheetHost Host => client.Sheets;

    /// <summary>
    /// Открыть локальные данные, не ожидая сеть.
    /// </summary>
    /// <returns>Завершение работы с каталогом.</returns>
    public async Task Show()
    {
        await Task.Run(() => store.Directory);
        Render();
        await Host.Open(sheet);
    }

    /// <summary>
    /// Обновить версию поиска, её состояние и закреплённые версии в настройках.
    /// </summary>
    private void Render()
    {
        sheet.Items.Clear();
        var index = store.Directory;
        var active = client.Running;
        sheet.Heading("V2Fly · " + index.Release.Tag);
        sheet.Note((active == null ? "Сохранено · " : "В сеансе · ") + ServiceCatalog.Versions(active ?? saved) +
            (active != null && active.Catalog != saved.Catalog ? "\nПосле подключения · " + ServiceCatalog.Versions(saved) : ""), "Text");
        string success = store.Success == 0 ? "" : "Успешная проверка · " +
            DateTimeOffset.FromUnixTimeSeconds(store.Success).LocalDateTime.ToString("g") + "\n";
        var status = sheet.Note(success + (store.Busy ? "Проверяем выпуск…" : store.Result));
        var automatic = sheet.Add(new ToggleField("Проверять раз в сутки", store.Auto));
        automatic.Changed = () =>
        {
            if (automatic.Value == store.Auto) return;
            try { store.Configure(automatic.Value); }
            catch (Exception)
            {
                automatic.Value = store.Auto;
                sheet.Error = "Не удалось записать настройку.";
            }
        };
        sheet.Add(Host.Action("Проверить сейчас", "RefreshCw", async () =>
        {
            if (store.Busy) { Render(); return; }
            status.Text = "Проверяем выпуск…";
            bool done = await Task.Run(() => store.Check(DateTimeOffset.UtcNow.ToUnixTimeSeconds(), true));
            if (sheet.Closed) return;
            Render();
            if (!done) sheet.Error = "Повторите через 30 секунд.";
        }));
        sheet.Add(Host.Action("Сравнить наборы", "GitCompareArrows", () => Compare(index)));
        sheet.Add(Host.Action("Импорт JSON", "FileJson", Import));
        if (store.CanRollback || saved.PreviousCatalog != null)
            sheet.Add(Host.Action("Откатить…", "Undo2", Rollback, tone: "Gold"));
        Search(index);
    }

    /// <summary>
    /// Искать по всем записям, включая неподдерживаемые и закреплённые.
    /// </summary>
    /// <param name="index">Справочник открытой версии.</param>
    private void Search(CatalogDirectory index)
    {
        var catalog = ServiceCatalog.Read(saved.Catalog);
        var options = index.Choices(catalog).ToArray();
        var matches = options;
        var query = sheet.Add(new TextField("Поиск по " + options.Length + " наборам"));
        var result = sheet.Add(new ChoiceField("Сервисы и категории", options.Select(x => x.Value).ToArray()));
        query.Changed = () =>
        {
            string filter = query.Value.Trim();
            matches = options.Where(p => p.Value.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                p.Key.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToArray();
            result.Options = matches.Select(p => p.Value).ToArray();
            result.Index = matches.Length == 0 ? -1 : 0;
        };
        sheet.Add(Host.Action("Состав набора", "List", () => result.Index < 0 ?
            Host.Tell("Сервисы", "Подходящих наборов нет.") : Details(Host, index.Describe(matches[result.Index].Key, catalog))));
        sheet.Note("Выберите наборы в редакторе группы. Полное покрытие сервисов не гарантировано.");
    }

    /// <summary>
    /// Предупредить о частичном покрытии и запросить выбор версии.
    /// </summary>
    /// <param name="index">Выбранный выпуск.</param>
    /// <returns>Закрытие просмотра.</returns>
    private async Task Compare(CatalogDirectory index)
    {
        var update = index.Propose(saved);
        if (!update.HasComplete && !update.HasPartial)
        {
            await Details(Host, "Нет изменений для применения.\n" + string.Join("\n", update.Notes));
            return;
        }
        var review = new SheetViewModel("Назначения · " + index.Release.Tag, "Сравнить", true);
        review.Note("Текущие правила сохранятся до подтверждения. Закройте панель, чтобы отложить.");
        if (update.HasPartial)
            review.Note("Частичные наборы включают только поддерживаемые адреса. Выражения regexp и keyword не действуют.", "Gold");
        if (update.Notes.Count > 0) review.Add(Changes(string.Join("\n", update.Notes), 7));
        var partial = new ToggleField("Сравнить также частичные наборы", !update.HasComplete);
        if (update.HasPartial && update.HasComplete) review.Add(partial);
        if (!update.HasComplete) review.Apply = "Сравнить частичное покрытие";
        review.Add(Host.Action("Отклонить этот выпуск", "X", () =>
        {
            store.Configure(dismiss: index.Release.Tag);
            Host.Close(review);
            return Task.CompletedTask;
        }, tone: "Gold"));
        if (await Host.Open(review)) await Replace(update.Build(partial.Value));
    }

    /// <summary>
    /// Восстановить прежние назначения или только версию поиска.
    /// </summary>
    /// <returns>Завершение отката.</returns>
    private async Task Rollback()
    {
        var form = new SheetViewModel("Откат каталога", "Закрыть") { ShowCancel = false };
        form.Note("Профили, закрепления, исключения и учтённый трафик не изменятся.");
        if (saved.PreviousCatalog != null)
            form.Add(Host.Action("Сравнить с прежними назначениями", "History", () =>
            {
                Host.Close(form);
                return Replace(ServiceCatalog.Read(saved.Catalog).Merge(ServiceCatalog.Read(saved.PreviousCatalog)), true);
            }));
        if (store.CanRollback)
            form.Add(Host.Action("Вернуть предыдущий выпуск поиска", "RotateCcw", () =>
            {
                store.Rollback();
                Host.Close(form);
                Render();
                return Task.CompletedTask;
            }));
        await Host.Open(form);
    }

    /// <summary>
    /// Проверить ограничения файла до разбора локального каталога.
    /// </summary>
    /// <returns>Завершение выбора и сравнения.</returns>
    private async Task Import()
    {
        var picker = new OpenFileDialog { Filter = "Каталог JSON|*.json", CheckFileExists = true };
        if (picker.ShowDialog() != true) return;
        if (new FileInfo(picker.FileName).Length > ServiceCatalog.MaxBytes)
            throw new DisplayError("Файл каталога превышает 1 МиБ.");
        var text = await File.ReadAllTextAsync(picker.FileName, new UTF8Encoding(false, true), sheet.Token);
        if (!sheet.Closed) await Replace(ServiceCatalog.Read(saved.Catalog).Import(ServiceCatalog.Read(text)));
    }

    /// <summary>
    /// Обновить снимок каталога через общее подтверждение маршрутов.
    /// </summary>
    /// <param name="catalog">Предлагаемая версия.</param>
    /// <param name="rollback">Признак отката.</param>
    /// <returns>Завершение проверки.</returns>
    private async Task Replace(string catalog, bool rollback = false)
    {
        if (client.Settings != saved)
            throw new DisplayError("Настройки изменились. Сравните назначения заново для актуальных групп.");
        var next = saved.Copy();
        next.PreviousCatalog = rollback ? null : saved.Catalog;
        next.Catalog = catalog;
        if (!await routes.Apply(next, null)) return;
        if (rollback)
        {
            try { store.Configure(dismiss: store.Directory.Release.Tag); }
            catch (Exception) { await Host.Tell("Откат выполнен", "Не удалось скрыть предложение обновления."); }
        }
        Host.Close(sheet);
    }

    /// <summary>
    /// Вывести состав или изменения с поддержкой выделения текста.
    /// </summary>
    /// <param name="host">Владелец панелей.</param>
    /// <param name="text">Подробности.</param>
    /// <param name="title">Заголовок.</param>
    /// <returns>Закрытие просмотра.</returns>
    internal static Task Details(SheetHost host, string text, string title = "Состав набора")
    {
        var form = new SheetViewModel(title, "Закрыть", true) { ShowCancel = false };
        form.Add(Changes(text, 21));
        return host.Open(form);
    }

    /// <summary>
    /// Поле с прокруткой и копированием больших списков.
    /// </summary>
    /// <param name="text">Строки изменений.</param>
    /// <param name="lines">Высота в строках.</param>
    /// <returns>Нередактируемое поле.</returns>
    private static TextField Changes(string text, int lines) =>
        new("Подробности", text, lines: lines) { ReadOnly = true, MaxLength = 0 };
}
