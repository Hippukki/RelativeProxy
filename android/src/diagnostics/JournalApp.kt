// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.app.Application
import android.os.Build
import java.io.File
import org.json.JSONObject

/** Общий журнал интерфейса и службы VPN. */
internal lateinit var journal: EventJournal
    private set

/** Единый индекс процесса. Активный VPN использует только свой сохранённый план. */
internal lateinit var catalogs: CatalogStore
    private set

/** Точка инициализации журнала приложения. */
class JournalApp : Application() {
    /** Открыть журнал и сохранить версии приложения и ядра. */
    override fun onCreate() {
        super.onCreate()
        val metadata =
            assets.open("metadata.json").bufferedReader().use { JSONObject(it.readText()) }
        catalogs =
            CatalogStore(File(noBackupFilesDir, "catalog"), metadata) {
                assets.open("dlc.dat_plain.yml").use { it.readBytes() }
            }
        journal = EventJournal(File(noBackupFilesDir, "logs"))
        val version = packageManager.getPackageInfo(packageName, 0).versionName
        journal.info(
            "AppStart",
            "platform=android api=${Build.VERSION.SDK_INT} version=$version engine=1.14.10",
        )
    }
}
