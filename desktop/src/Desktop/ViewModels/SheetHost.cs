// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace RelativeProxy;

/// <summary>
/// Стек боковых панелей. Родитель остаётся жив, пока пользователь проверяет или подтверждает черновик.
/// </summary>
internal sealed partial class SheetHost : ObservableObject
{
    /// <summary>
    /// Незавершённые сценарии от основной формы до верхнего подтверждения.
    /// </summary>
    private readonly Stack<SheetViewModel> sheets = new();

    /// <summary>
    /// Общий таймер коротких сообщений. Повторный успех продлевает показ последнего результата.
    /// </summary>
    private readonly DispatcherTimer timeout = new() { Interval = TimeSpan.FromSeconds(3) };

    /// <summary>
    /// Неблокирующее подтверждение действия без реквизитов и содержимого буфера обмена.
    /// </summary>
    [ObservableProperty] private string notice;

    /// <summary>
    /// Подготовить скрытие уведомлений на диспетчере окна.
    /// </summary>
    public SheetHost() => timeout.Tick += (_, _) => ClearNotice();

    /// <summary>
    /// Сообщить об успехе без смены редактора и перехвата фокуса.
    /// </summary>
    /// <param name="message">Короткий результат выполненного действия.</param>
    internal void Notify(string message)
    {
        timeout.Stop();
        Notice = message;
        timeout.Start();
    }

    /// <summary>
    /// Убрать результат по таймеру или перед следующим вопросом.
    /// </summary>
    private void ClearNotice()
    {
        timeout.Stop();
        Notice = null;
    }

    /// <summary>
    /// Только верхняя панель доступна с клавиатуры.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOpen))]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    private SheetViewModel current;

    /// <summary>
    /// Признак затемнения основной страницы.
    /// </summary>
    public bool IsOpen => Current != null;

    /// <summary>
    /// Разрешает команды фоновой страницы и трея.
    /// </summary>
    public bool IsIdle => Current == null;

    /// <summary>
    /// Показать редактор и асинхронно дождаться ответа.
    /// </summary>
    /// <param name="sheet">Заполненная форма.</param>
    /// <returns>Истина, если изменения приняты.</returns>
    public Task<bool> Open(SheetViewModel sheet)
    {
        ClearNotice();
        sheets.Push(sheet);
        Current = sheet;
        return sheet.Result.Task;
    }

    /// <summary>
    /// Прервать панель вместе с её вложенными подтверждениями, если исходные данные устарели.
    /// </summary>
    /// <param name="sheet">Панель, потерявшая источник данных.</param>
    public void Dismiss(SheetViewModel sheet)
    {
        if (!sheets.Contains(sheet))
            return;
        while (Current != sheet)
            Close(Current);
        Close(sheet);
    }

    /// <summary>
    /// Вернуться на предыдущий уровень, не позволяя старому запросу закрыть новую форму.
    /// </summary>
    /// <param name="sheet">Панель, от которой поступил ответ.</param>
    /// <param name="accept">Решение пользователя.</param>
    public void Close(SheetViewModel sheet, bool accept = false)
    {
        if (sheet == null || Current != sheet)
            return;
        sheets.Pop();
        Current = sheets.FirstOrDefault();
        sheet.Finish(accept);
    }

    /// <summary>
    /// Отменить только верхний диалог.
    /// </summary>
    [RelayCommand]
    public void Back()
    {
        if (Current?.CanGoBack == true)
            Close(Current);
    }

    /// <summary>
    /// Запросить отдельное подтверждение потенциально опасного действия.
    /// </summary>
    /// <param name="title">Вопрос.</param>
    /// <param name="message">Последствия операции.</param>
    /// <param name="action">Подпись кнопки.</param>
    /// <returns>Ответ пользователя.</returns>
    public Task<bool> Ask(string title, string message, string action)
    {
        var sheet = new SheetViewModel(title, action) { IsDialog = true };
        sheet.Note(message, "Text");
        return Open(sheet);
    }

    /// <summary>
    /// Показать пояснение или ошибку с сохранением контекста.
    /// </summary>
    /// <param name="title">Заголовок.</param>
    /// <param name="message">Текст без секретов.</param>
    /// <param name="tone">Ключ цвета в теме.</param>
    /// <returns>Завершение просмотра.</returns>
    public Task<bool> Tell(string title, string message, string tone = "Text")
    {
        var sheet = new SheetViewModel(title, "Понятно") { IsDialog = true, ShowCancel = false };
        sheet.Note(message, tone);
        return Open(sheet);
    }

    /// <summary>
    /// Перехватить ошибки пользовательского действия и оставить редактор открытым.
    /// </summary>
    /// <param name="action">Операция из модели представления.</param>
    /// <returns>Команда, защищённая от повторного запуска.</returns>
    public IAsyncRelayCommand Command(Func<Task> action) => new AsyncRelayCommand(async () =>
    {
        var origin = Current;
        try
        { await action(); }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (origin != null && origin == Current)
                origin.Error = DisplayError.SafeMessage(ex);
            else if (origin == null || !origin.Closed)
                await Tell("Внимание", DisplayError.SafeMessage(ex), "Rose");
        }
    });

    /// <summary>
    /// Создать действие для списка или панели.
    /// </summary>
    /// <param name="label">Название.</param>
    /// <param name="icon">Значок из темы.</param>
    /// <param name="action">Сценарий.</param>
    /// <param name="detail">Подробность второй строкой.</param>
    /// <param name="tone">Цвет значка.</param>
    /// <returns>Строка, связанная с командой.</returns>
    public ActionItem Action(string label, string icon, Func<Task> action, string detail = null, string tone = "Mint")
        => new(label, icon, Command(action), detail, tone);
}
