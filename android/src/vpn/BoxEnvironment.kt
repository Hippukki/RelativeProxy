// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.content.Context
import io.nekohasekai.libbox.Libbox
import io.nekohasekai.libbox.OverrideOptions
import io.nekohasekai.libbox.SetupOptions
import java.io.File

/** Единая инициализация libbox для VPN и проверки отдельного сервера. */
internal object BoxEnvironment {
    /** Признак готовности библиотеки в текущем процессе. */
    private var initialized = false

    /** Зарезервировать место отчёта, исключив запись конфигурации с реквизитами. */
    fun initialize(context: Context) {
        if (initialized) return
        val reserved = File(context.filesDir, "configuration.json")
        if (reserved.isFile) check(reserved.delete())
        check(reserved.isDirectory || reserved.mkdir())
        go.Seq.setContext(context.applicationContext)
        Libbox.setup(
            SetupOptions().apply {
                basePath = context.filesDir.absolutePath
                workingPath = context.cacheDir.absolutePath
                tempPath = context.cacheDir.absolutePath
                fixAndroidStack = true
                logMaxLines = 256
                crashReportSource = "engine"
            }
        )
        initialized = true
    }

    /** Проверить один сервер вне сеанса, не создавая системный VPN. */
    fun checkProfile(context: Context, spec: ServerSpec): ExitReading {
        initialize(context)
        val port = ProbePort()
        val config = testServerConfig(spec, port)
        Libbox.checkConfig(config)
        val platform = Platform(context.applicationContext, { error("No TUN for probe") }, {}, {})
        val controller = Libbox.newCommandServer(platform, platform)
        try {
            controller.start()
            controller.startOrReloadService(config, OverrideOptions())
            return ExitReading.measure(port, "test")
        } finally {
            runCatching { controller.closeService() }
            runCatching { controller.close() }
            platform.release()
        }
    }
}
