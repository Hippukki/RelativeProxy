// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;

namespace RelativeProxy
{
    /// <summary>
    /// Два равноценных назначения. Обрабатывается редактором до изменения рабочего снимка.
    /// </summary>
    internal sealed class RuleConflict : Exception
    {
        /// <summary>
        /// Первое назначение в порядке редактора.
        /// </summary>
        public readonly RuleMatch First;

        /// <summary>
        /// Второе назначение с тем же приоритетом.
        /// </summary>
        public readonly RuleMatch Second;

        /// <summary>
        /// Описать обе стороны для явного выбора.
        /// </summary>
        /// <param name="first">Первое совпавшее правило.</param>
        /// <param name="second">Конфликтующее назначение.</param>
        public RuleConflict(RuleMatch first, RuleMatch second)
            : base("«" + first.Member.Name + "» есть в группах «" + first.Group.Name + "» и «" + second.Group.Name + "».")
        {
            First = first;
            Second = second;
        }
    }
}
