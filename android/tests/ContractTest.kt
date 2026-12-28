// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import org.junit.Test

/** Тот же набор проверок в Gradle и в межплатформенном прогоне с Desktop. */
class ContractTest {
    /** Запустить локальную проверку с необязательными примерами передачи с Windows. */
    @Test
    fun clientContract() {
        val desktop = System.getProperty("rp.desktop").orEmpty()
        val qr = System.getProperty("rp.qr").orEmpty()
        check(desktop.isBlank() == qr.isBlank()) { "Provide both Desktop and QR fixtures" }
        main(if (desktop.isBlank()) emptyArray() else arrayOf(desktop, qr))
    }
}
