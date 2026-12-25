// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <summary>
    /// Настройки оболочки Windows и восстановление сети после сбоя.
    /// </summary>
    internal sealed class PreferencesWindow : EditorWindow
    {
        /// <summary>
        /// Создать окно с текущей настройкой автозапуска.
        /// </summary>
        /// <param name="auto">Истина для запуска в трее или отсутствие доступа к параметру.</param>
        /// <param name="busy">Признак работающего сетевого процесса.</param>
        /// <param name="save">Сохранение изменённого автозапуска.</param>
        public PreferencesWindow(bool? auto, bool busy, Action<bool> save) : base("Настройки", "Готово", 466, 512)
        {
            Body.Note("При входе в Windows", Theme.Text, 16, true);
            var startup = Body.Append(new Toggle(Body.ScaleFactor, "Запускать Relative Proxy в трее")
            {
                Enabled = auto.HasValue,
                Checked = auto == true
            }, 36);
            Body.Note(auto.HasValue ? "Туннель останется выключенным до подключения." :
                "Windows не предоставила доступ к автозапуску.", auto.HasValue ? Theme.Soft : Theme.Amber);

            Body.Note("Восстановление сети", Theme.Text, 16, true);
            Body.Note(busy ? "Сначала отключите туннель." :
                "Если после сбоя пропал интернет, снимите блокировку. Для этого нужны права администратора.");
            var recover = Body.Button("Восстановить сеть", () => DialogResult = DialogResult.Retry,
                Surface.Secondary, Glyph.Undo);
            recover.Enabled = !busy;
            Body.Row(recover);
            Body.Note("Relative Proxy  ·  " + typeof(MainWindow).Assembly.GetName().Version.ToString(3), Theme.Hint, 13);
            Submit = () =>
            {
                if (auto.HasValue && auto.Value != startup.Checked)
                    save(startup.Checked);
                return true;
            };
        }
    }
}
