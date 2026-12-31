// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.content.Context
import android.content.ContextWrapper
import android.util.Log
import java.io.File
import java.security.KeyStore
import java.util.UUID
import javax.crypto.Cipher
import javax.crypto.SecretKey

/**
 * Проверить миграцию через настоящий Android Keystore в отдельном каталоге тестового APK.
 *
 * @param context Контекст тестового приложения.
 */
internal fun checkVaultMigration(context: Context) {
    val directory = File(context.cacheDir, "migration-" + UUID.randomUUID())
    check(directory.mkdir())
    val testContext =
        object : ContextWrapper(context) {
            /** Поместить настройки проверки в отдельный временный каталог. */
            override fun getNoBackupFilesDir(): File = directory
        }
    val file = File(directory, "profiles.v1")
    try {
        Vault.save(testContext, ClientSettings())
        val key =
            KeyStore.getInstance("AndroidKeyStore")
                .apply { load(null) }
                .getKey("relative.profiles.v1", null) as SecretKey
        val old =
            BundleV1(
                listOf(
                    Profile("Офис", "https", "proxy.example", 443, "demo", "old-test-password"),
                    Profile("Дом", "http", "home.example", 8080, "demo", "second-test-password"),
                ),
                Rules(
                    false,
                    listOf(
                        Rule("domain", "video.example", true),
                        Rule("android", "test.bank", false),
                    ),
                ),
                1,
            )
        val cipher = Cipher.getInstance("AES/GCM/NoPadding")
        cipher.init(Cipher.ENCRYPT_MODE, key)
        val before = cipher.iv + cipher.doFinal(old.json().toString().toByteArray())
        file.writeBytes(before)
        val migrated = Vault.load(testContext)
        check(migrated.profiles == old.profiles && migrated.activeId == null)
        val route = migrated.groups.single { it.id == "v1-proxy" }
        check(route.target == "profile" && route.ref == migrated.manual[1].id)
        check(migrated.rest.target == "direct" && migrated.groups.any { it.id == "v1-direct" })
        val after = file.readBytes()
        check(
            !after.contentEquals(before) &&
                !String(after, Charsets.UTF_8).contains("old-test-password")
        )
        check(migrated == Vault.load(testContext) && file.readBytes().contentEquals(after))
        val edited = migrated.groups.map {
            if (it.id == route.id) it.copy(ref = migrated.manual.first().id) else it
        }
        val next = Vault.save(testContext, migrated.copy(groups = edited))
        check(Vault.load(testContext) == next && next.activeId == null)
        check(next.groups.single { it.id == route.id }.ref == next.manual.first().id)
        check(runCatching { Vault.save(testContext, migrated) }.isFailure)
        check(Vault.load(testContext) == next)
        val savedSettings = file.readBytes()
        check(runCatching { Vault.save(testContext, next.copy(catalog = "{}")) }.isFailure)
        val duplicate =
            RouteGroup("Ещё", listOf(RouteMember("domain", "video.example")), target = "direct")
        check(
            runCatching {
                    Vault.save(
                        testContext,
                        next.copy(single = true, groups = next.groups + duplicate),
                    )
                }
                .isFailure
        )
        check(file.readBytes().contentEquals(savedSettings) && Vault.load(testContext) == next)
        file.writeBytes(byteArrayOf(1, 2, 3))
        check(runCatching { Vault.load(testContext) }.isFailure && file.length() == 3L)
        val today = java.time.LocalDate.now()
        val row = TrafficKey("proxy", "paid", "work", "Работа", "Codex", "test.app")
        val packet = TrafficDay(today)
        packet.rows[row] = TrafficRow(row, 10, 90)
        packet.alerts.add("paid/" + TrafficDates.period(today, 1))
        Vault.openArchive(testContext).add(packet)
        val restored =
            Vault.openArchive(testContext).seed(listOf(TrafficLimit("paid", 100)), today).single()
        check(restored.warned && restored.used == 100L && !restored.unavailable)
        val saved = File(directory, "traffic/$today.bin")
        check("Codex" !in saved.readText())
        saved.delete()
        File(directory, "traffic").delete()
        Log.i("RPCheck", "Keystore traffic history and budget restart passed")
        Log.i("RPCheck", "Keystore migration, reload and stale editor passed")
    } finally {
        file.delete()
        directory.delete()
    }
}

/** Тестовый план использует те же закреплённые условия, что и редактор. */
internal fun testCatalog(): ServiceCatalog {
    val items = listOf("youtube", "twitch", "chatgpt").map { RouteMember("service", it) }
    val data = ClientSettings(groups = listOf(RouteGroup("Пример", items, target = "direct")))
    return ServiceCatalog.read(catalogs.directory.pin(data))
}
