// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.content.Context
import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyProperties
import android.util.AtomicFile
import java.io.File
import java.security.KeyStore
import javax.crypto.Cipher
import javax.crypto.KeyGenerator
import javax.crypto.SecretKey
import javax.crypto.spec.GCMParameterSpec

/** Хранилище профилей и маршрутов с ключом Android Keystore. */
object Vault {
    /** Имя ключа первой версии хранилища. */
    private const val ALIAS = "relative.profiles.v1"

    /**
     * Найти файл настроек вне резервного копирования.
     *
     * @param c Контекст приложения.
     * @return Файл с атомарной заменой содержимого.
     */
    private fun file(c: Context) = AtomicFile(File(c.noBackupFilesDir, "profiles.v1"))

    /**
     * Получить ключ хранилища.
     *
     * @param create Разрешить создание ключа при его отсутствии.
     * @return Ключ шифрования настроек.
     */
    private fun key(create: Boolean): SecretKey {
        val ks = KeyStore.getInstance("AndroidKeyStore").apply { load(null) }
        (ks.getKey(ALIAS, null) as? SecretKey)?.let {
            return it
        }
        check(create)
        val generator = KeyGenerator.getInstance(KeyProperties.KEY_ALGORITHM_AES, "AndroidKeyStore")
        generator.init(
            KeyGenParameterSpec.Builder(
                    ALIAS,
                    KeyProperties.PURPOSE_ENCRYPT or KeyProperties.PURPOSE_DECRYPT,
                )
                .setBlockModes(KeyProperties.BLOCK_MODE_GCM)
                .setKeySize(256)
                .setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE)
                .build()
        )
        return generator.generateKey()
    }

    /**
     * Расшифровать и проверить сохранённые настройки.
     *
     * @param c Контекст приложения.
     * @return Сохранённые данные или пустой набор при первом запуске.
     */
    @Synchronized
    fun load(c: Context): BundleV1 {
        val f = file(c)
        if (!f.baseFile.exists()) return BundleV1()
        val data = f.readFully()
        val cipher = Cipher.getInstance("AES/GCM/NoPadding")
        cipher.init(Cipher.DECRYPT_MODE, key(false), GCMParameterSpec(128, data, 0, 12))
        val plain = cipher.doFinal(data, 12, data.size - 12)
        try {
            return BundleV1.read(plain.toString(Charsets.UTF_8))
        } finally {
            plain.fill(0)
        }
    }

    /**
     * Зашифровать и атомарно заменить настройки.
     *
     * @param c Контекст приложения.
     * @param data Новые профили и маршруты.
     */
    @Synchronized
    fun save(c: Context, data: BundleV1) {
        val cipher = Cipher.getInstance("AES/GCM/NoPadding")
        cipher.init(Cipher.ENCRYPT_MODE, key(true))
        val plain = data.json().toString().toByteArray()
        val encrypted =
            try {
                cipher.doFinal(plain)
            } finally {
                plain.fill(0)
            }
        check(cipher.iv.size == 12)
        val f = file(c)
        val stream = f.startWrite()
        try {
            stream.write(cipher.iv)
            stream.write(encrypted)
            f.finishWrite(stream)
        } catch (e: Exception) {
            f.failWrite(stream)
            throw e
        }
    }

    /**
     * Удалить локальные настройки и ключ приложения.
     *
     * @param c Контекст приложения.
     */
    @Synchronized
    fun reset(c: Context) {
        file(c).delete()
        KeyStore.getInstance("AndroidKeyStore").apply {
            load(null)
            deleteEntry(ALIAS)
        }
    }
}
