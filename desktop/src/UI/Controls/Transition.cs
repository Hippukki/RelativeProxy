// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

using System;
using System.Diagnostics;
using System.Windows.Forms;

namespace RelativeProxy
{
    /// <summary>
    /// Плавный переход между состояниями элемента. Таймер работает только во время движения.
    /// </summary>
    internal sealed class Transition
    {
        /// <summary>
        /// Элемент, которому нужна перерисовка.
        /// </summary>
        readonly Control owner;

        /// <summary>
        /// Начало движения по монотонным часам.
        /// </summary>
        readonly Stopwatch elapsed = new Stopwatch();

        /// <summary>
        /// Таймер потока интерфейса. Создаётся при первом взаимодействии.
        /// </summary>
        Timer timer;

        /// <summary>
        /// Значение в начале перехода, в том числе при смене направления.
        /// </summary>
        float origin;

        /// <summary>
        /// Конечное значение интенсивности.
        /// </summary>
        float target;

        /// <summary>
        /// Текущая интенсивность от нуля до единицы.
        /// </summary>
        public float Value { get; private set; }

        /// <summary>
        /// Привязать время жизни анимации к элементу.
        /// </summary>
        /// <param name="owner">Перерисовываемый элемент.</param>
        public Transition(Control owner)
        {
            this.owner = owner;
            owner.Disposed += (sender, args) => timer?.Dispose();
        }

        /// <summary>
        /// Перейти к выбранному состоянию с учётом системных настроек анимации.
        /// </summary>
        /// <param name="active">Истина при включении подсветки или переключателя.</param>
        public void Move(bool active)
        {
            float next = active ? 1f : 0f;
            if (next == target || owner.IsDisposed)
                return;
            target = next;
            if (!owner.Visible || !owner.IsHandleCreated || !SystemInformation.IsMenuAnimationEnabled ||
                SystemInformation.HighContrast)
            {
                timer?.Stop();
                Value = target;
                owner.Invalidate();
                return;
            }
            if (timer == null)
            {
                timer = new Timer { Interval = 15 };
                timer.Tick += Advance;
            }
            origin = Value;
            elapsed.Restart();
            timer.Start();
        }

        /// <summary>
        /// Рассчитать кадр с замедлением перед остановкой.
        /// </summary>
        /// <param name="sender">Таймер элемента.</param>
        /// <param name="args">Событие таймера.</param>
        void Advance(object sender, EventArgs args)
        {
            float remaining = Math.Max(0, 1f - elapsed.ElapsedMilliseconds / 145f);
            if (remaining <= 0 || !owner.Visible)
            {
                Value = target;
                timer.Stop();
            }
            else
                Value = target + (origin - target) * remaining * remaining;
            owner.Invalidate();
        }
    }
}
