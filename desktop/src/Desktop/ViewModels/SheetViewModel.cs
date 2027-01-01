// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.ObjectModel;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace RelativeProxy;

/// <summary>
/// Состояние панели или диалога. Поля привязаны к черновику до успешного подтверждения.
/// </summary>
internal sealed partial class SheetViewModel : ObservableObject
{
    /// <summary>
    /// Сигнал окончания просмотра или редактирования.
    /// </summary>
    internal TaskCompletionSource<bool> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// Отмена фоновых запросов при уходе из редактора.
    /// </summary>
    private readonly CancellationTokenSource lifetime = new();

    /// <summary>
    /// Токен действует и под вложенным подтверждением.
    /// </summary>
    public CancellationToken Token { get; }

    /// <summary>
    /// Заголовок редактора.
    /// </summary>
    public string Title { get; }

    /// <summary>
    /// Ширина по макету для обычных и сложных форм.
    /// </summary>
    public double Width { get; private init; }

    /// <summary>
    /// Показать короткое сообщение или вопрос по центру окна в том же стеке, что и редактор.
    /// </summary>
    public bool IsDialog { get; init; }

    /// <summary>
    /// Дополнительная строка и значок только у окон сведений.
    /// </summary>
    public DetailsHeader Header { get; private init; }

    /// <summary>
    /// Отличает просмотр сведений от вопроса с подтверждением.
    /// </summary>
    public bool IsDetails => Header != null;

    /// <summary>
    /// Закрытие просмотра не отменяет изменений в редакторе.
    /// </summary>
    public string CancelLabel { get; init; } = "Отмена";

    /// <summary>
    /// Необязательная подсказка к основному действию, видимая и при прокрутке формы.
    /// </summary>
    [ObservableProperty] private string footerHint;

    /// <summary>
    /// Альтернативное действие у форм, для которых достаточно одной кнопки.
    /// </summary>
    public bool ShowCancel { get; init; } = true;

    /// <summary>
    /// Содержимое формы в порядке обхода клавишей Tab.
    /// </summary>
    public ObservableCollection<object> Items { get; } = new();

    /// <summary>
    /// Подпись основного действия.
    /// </summary>
    [ObservableProperty] private string apply;

    /// <summary>
    /// Текст последней ошибки остаётся у кнопки подтверждения.
    /// </summary>
    [ObservableProperty] private string error;

    /// <summary>
    /// Временная блокировка отправки, например до окончания загрузки.
    /// </summary>
    [ObservableProperty] private bool canApply = true;

    /// <summary>
    /// Индикатор сохранения или загрузки.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGoBack))]
    private bool busy;

    /// <summary>
    /// После подтверждения дождаться записи выбора, чтобы отмена не расходилась с сохранённым ответом.
    /// </summary>
    public bool CanGoBack => !IsDialog || !Busy;

    /// <summary>
    /// Обработчик проверки и записи. Возврат false оставляет форму открытой.
    /// </summary>
    public Func<Task<bool>> Submit { get; set; }

    /// <summary>
    /// Очистка связанных ресурсов при любом способе закрытия.
    /// </summary>
    public event Action Closing;

    /// <summary>
    /// Завершённые панели не должны получать результаты фоновой работы.
    /// </summary>
    public bool Closed => Result.Task.IsCompleted;

    /// <summary>
    /// Создать панель с фиксированными заголовком и нижней строкой.
    /// </summary>
    /// <param name="title">Название.</param>
    /// <param name="apply">Основная кнопка.</param>
    /// <param name="large">Для списков и длинных назначений.</param>
    public SheetViewModel(string title, string apply = "Готово", bool large = false)
    {
        Title = title;
        Apply = apply;
        Width = large ? 542 : 438;
        Token = lifetime.Token;
    }

    /// <summary>
    /// Открывать короткие сведения по центру. При наличии действия оно ведёт к отдельному редактору.
    /// </summary>
    /// <param name="title">Заголовок.</param>
    /// <param name="subtitle">Источник или направление под заголовком.</param>
    /// <param name="icon">Значок из темы.</param>
    /// <param name="tone">Цвет значка.</param>
    /// <param name="action">Переход к редактированию либо единственная кнопка закрытия при отсутствии перехода.</param>
    /// <param name="badge">Оформление группы вместо стандартного значка.</param>
    /// <returns>Диалог с высотой по содержимому.</returns>
    public static SheetViewModel Details(string title, string subtitle, string icon, string tone,
        string action = null, GroupStyle badge = null) => new(title, action ?? "Понятно")
    {
        Header = new DetailsHeader(title, subtitle, icon, tone, badge),
        Width = 476,
        IsDialog = true,
        CancelLabel = "Закрыть",
        ShowCancel = action != null
    };

    /// <summary>
    /// Добавить компонент в форму и вернуть для дальнейшей привязки.
    /// </summary>
    /// <param name="item">Элемент формы.</param>
    /// <returns>Добавленная модель.</returns>
    public T Add<T>(T item)
    {
        Items.Add(item);
        return item;
    }

    /// <summary>
    /// Вывести объяснение с переносом по ширине.
    /// </summary>
    /// <param name="text">Содержание.</param>
    /// <param name="tone">Цвет текста.</param>
    /// <returns>Изменяемая подпись.</returns>
    public NoteItem Note(string text, string tone = "Muted") => Add(new NoteItem(text, tone));

    /// <summary>
    /// Добавить заголовок группы полей.
    /// </summary>
    /// <param name="text">Название раздела.</param>
    public void Heading(string text) => Add(new NoteItem(text, "Text", true));

    /// <summary>
    /// Проверить данные и закрыть только свою форму.
    /// </summary>
    /// <param name="host">Владелец стека.</param>
    /// <returns>Завершение операции записи или проверки.</returns>
    [RelayCommand]
    public async Task Accept(SheetHost host)
    {
        if (host.Current != this || !CanApply || Busy)
            return;
        Error = null;
        Busy = true;
        try
        {
            if (Submit == null || await Submit())
                host.Close(this, true);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Error = DisplayError.SafeMessage(ex); }
        finally { Busy = false; }
    }

    /// <summary>
    /// Отменить запросы и сообщить результат вызывающему коду.
    /// </summary>
    /// <param name="accepted">Решение пользователя.</param>
    internal void Finish(bool accepted)
    {
        lifetime.Cancel();
        lifetime.Dispose();
        Result.TrySetResult(accepted);
        Closing?.Invoke();
    }
}
