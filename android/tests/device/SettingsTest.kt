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
        check(migrated.profiles == old.profiles && migrated.activeProfile == old.activeProfile)
        check(migrated.effectiveRules == old.effectiveRules)
        val after = file.readBytes()
        check(
            !after.contentEquals(before) &&
                !String(after, Charsets.UTF_8).contains("old-test-password")
        )
        check(migrated == Vault.load(testContext) && file.readBytes().contentEquals(after))
        val next = Vault.save(testContext, migrated.copy(activeId = migrated.manual.first().id))
        check(Vault.load(testContext) == next && next.activeProfile == old.profiles.first())
        check(runCatching { Vault.save(testContext, migrated) }.isFailure)
        check(Vault.load(testContext) == next)
        file.writeBytes(byteArrayOf(1, 2, 3))
        check(runCatching { Vault.load(testContext) }.isFailure && file.length() == 3L)
        Log.i("RPCheck", "Keystore migration, reload and stale editor passed")
    } finally {
        file.delete()
        directory.delete()
    }
}
