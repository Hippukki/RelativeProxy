// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Collections.Generic;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;

namespace RelativeProxy;

/// <summary>
/// Действие с названием, пояснением и векторной пиктограммой.
/// </summary>
internal sealed record ActionItem(string Label, string Icon, ICommand Command, string Detail = null, string Tone = "Mint");

/// <summary>
/// Параметр для чтения. Подпись и значение переносятся независимо от длины текста.
/// </summary>
internal sealed record FactItem(string Label, string Value);

/// <summary>
/// Пояснение или заголовок в панели.
/// </summary>
internal sealed partial class NoteItem(string caption, string color = "Muted", bool heading = false) : ObservableObject
{
    /// <summary>
    /// Сообщение может обновляться вместе с состоянием сети.
    /// </summary>
    [ObservableProperty] private string text = caption;

    /// <summary>
    /// Ключ кисти.
    /// </summary>
    [ObservableProperty] private string tone = color;

    /// <summary>
    /// Выделить раздел полужирным.
    /// </summary>
    public bool Heading { get; } = heading;
}

/// <summary>
/// Общая видимость и доступность полей редактора.
/// </summary>
internal abstract partial class EditorField(string label) : ObservableObject
{
    /// <summary>
    /// Название для подписи и средств доступности.
    /// </summary>
    public string Label { get; } = label;

    /// <summary>
    /// Применимость в текущем режиме.
    /// </summary>
    [ObservableProperty] private bool visible = true;

    /// <summary>
    /// Разрешение редактировать значение.
    /// </summary>
    [ObservableProperty] private bool enabled = true;
}

/// <summary>
/// Поле с обычным, многострочным или маскированным вводом.
/// </summary>
internal sealed partial class TextField(string label, string initial = "", bool secret = false, int lines = 1)
    : EditorField(label)
{
    /// <summary>
    /// Черновой ввод. Значения паролей не отображаются как обычный текст.
    /// </summary>
    [ObservableProperty] private string value = initial ?? "";

    /// <summary>
    /// Скрыть содержимое от посторонних.
    /// </summary>
    public bool Secret { get; } = secret;

    /// <summary>
    /// Показывать кнопку временного раскрытия только у пароля ручного профиля.
    /// </summary>
    public bool CanReveal { get; init; }

    /// <summary>
    /// Высота полей со списками строк.
    /// </summary>
    public int Lines { get; } = lines;

    /// <summary>
    /// Разрешить переносы строк.
    /// </summary>
    public bool Multiline => Lines > 1;

    /// <summary>
    /// Максимальная длина с учётом ограничений хранилища и импорта.
    /// </summary>
    public int MaxLength { get; init; } = 8192;

    /// <summary>
    /// Текст для копирования без изменения.
    /// </summary>
    public bool ReadOnly { get; init; }

    /// <summary>
    /// Обновить поиск или производные значения по мере набора.
    /// </summary>
    /// <param name="value">Текущее содержимое.</param>
    partial void OnValueChanged(string value) => Changed?.Invoke();

    /// <summary>
    /// Обработчик зависимых полей.
    /// </summary>
    public Action Changed { get; set; }
}

/// <summary>
/// Переключатель параметра или отметка в списке.
/// </summary>
internal sealed partial class ToggleField(string label, bool initial = false, string detail = null) : EditorField(label)
{
    /// <summary>
    /// Разъяснение настройки.
    /// </summary>
    public string Detail { get; } = detail;

    /// <summary>
    /// Текущее положение переключателя.
    /// </summary>
    [ObservableProperty] private bool value = initial;

    /// <summary>
    /// Обновление зависимых полей.
    /// </summary>
    public Action Changed { get; set; }

    /// <summary>
    /// Уведомить владельца формы.
    /// </summary>
    /// <param name="value">Новое положение.</param>
    partial void OnValueChanged(bool value) => Changed?.Invoke();
}

/// <summary>
/// Выбор одной из подписанных альтернатив по индексу.
/// </summary>
internal sealed partial class ChoiceField(string label, IReadOnlyList<string> labels, int initial = 0) : EditorField(label)
{
    /// <summary>
    /// Подписи без добавления секретных данных к тексту.
    /// </summary>
    [ObservableProperty] private IReadOnlyList<string> options = labels;

    /// <summary>
    /// Текущий вариант, минус один означает отсутствие выбора.
    /// </summary>
    [ObservableProperty] private int index = initial;

    /// <summary>
    /// Изменить связанные варианты после выбора.
    /// </summary>
    public Action Changed { get; set; }

    /// <summary>
    /// Обновить зависимые поля.
    /// </summary>
    /// <param name="value">Выбранный индекс.</param>
    partial void OnIndexChanged(int value)
    {
        if (value >= 0) Changed?.Invoke();
    }
}
