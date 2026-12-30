// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.content.Context
import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyProperties
import android.util.AtomicFile
import java.io.File
import java.security.KeyStore
import java.security.SecureRandom
import java.time.LocalDate
import javax.crypto.Cipher
import javax.crypto.KeyGenerator
import javax.crypto.SecretKey
import javax.crypto.spec.GCMParameterSpec
import org.json.JSONObject

/** Хранилище профилей и маршрутов с ключом Android Keystore. */
object Vault {
    /** Имя ключа первой версии хранилища. */
    private const val ALIAS = "relative.profiles.v1"

    /**
     * Найти файл настроек вне резервного копирования.
     *
     * @param context Контекст приложения.
     * @return Файл с атомарной заменой содержимого.
     */
    private fun file(context: Context) = AtomicFile(File(context.noBackupFilesDir, "profiles.v1"))

    /**
     * Сохранить ключ привязки до первого запроса. При отмене предпросмотра ID останется прежним.
     *
     * @param context Контекст приложения.
     * @return Отдельный буфер, который очищает вызывающий код.
     */
    @Synchronized
    internal fun subscriptionKey(context: Context): ByteArray {
        val file = AtomicFile(File(context.noBackupFilesDir, "subscriptions.key"))
        val alias = "relative.subscriptions.v1"
        return decrypt(file, alias, null)
            ?: ByteArray(32).also {
                SecureRandom().nextBytes(it)
                encrypt(file, alias, null, it)
            }
    }

    /**
     * Получить ключ хранилища.
     *
     * @param alias Имя ключа настроек или независимого хранилища трафика.
     * @param create Разрешить создание ключа при его отсутствии.
     * @return Ключ шифрования настроек.
     */
    private fun key(create: Boolean, alias: String = ALIAS): SecretKey {
        val ks = KeyStore.getInstance("AndroidKeyStore").apply { load(null) }
        (ks.getKey(alias, null) as? SecretKey)?.let {
            return it
        }
        check(create)
        val generator = KeyGenerator.getInstance(KeyProperties.KEY_ALGORITHM_AES, "AndroidKeyStore")
        generator.init(
            KeyGenParameterSpec.Builder(
                    alias,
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
     * @param context Контекст приложения.
     * @return Сохранённые данные или пустой набор при первом запуске.
     */
    @Synchronized
    internal fun load(context: Context): ClientSettings {
        val storageFile = file(context)
        val plain = decrypt(storageFile, ALIAS, null) ?: return ClientSettings(rest = RouteGroup.rest(false))
        try {
            val text = plain.toString(Charsets.UTF_8)
            val root = JSONObject(text)
            if (root.get("version") == 1) {
                val migrated = ClientSettings.migrate(BundleV1.read(text)).bindSavedRoutes()
                write(context, migrated)
                return migrated
            }
            return catalogs.migrate(ClientSettings.read(root).also(::validateRoutes)).bindSavedRoutes()
        } finally {
            plain.fill(0)
        }
    }

    /**
     * Зашифровать и атомарно заменить настройки.
     *
     * @param context Контекст приложения.
     * @param data Новые профили и маршруты.
     */
    @Synchronized
    internal fun save(context: Context, data: ClientSettings): ClientSettings {
        if (file(context).baseFile.exists()) check(load(context).revision == data.revision)
        val next = data.bindSavedRoutes().copy(revision = newId())
        write(context, next)
        return next
    }

    /** Проверить также временно не применяемые группы до записи или возврата данных экрану. */
    private fun validateRoutes(data: ClientSettings) {
        RuleIndex(data.allGroups, ServiceCatalog.read(data.catalog))
    }

    /** Перед заменой файла проверить обратное чтение и сохранить существующий ключ устройства. */
    private fun write(context: Context, data: ClientSettings) {
        validateRoutes(data)
        val plain = data.json().toString().toByteArray()
        try {
            check(ClientSettings.read(JSONObject(plain.toString(Charsets.UTF_8))) == data)
            encrypt(file(context), ALIAS, null, plain)
        } finally {
            plain.fill(0)
        }
    }

    /** Расшифровать файл и проверить, что запись принадлежит выбранному дню. */
    private fun decrypt(storageFile: AtomicFile, alias: String, purpose: String?): ByteArray? {
        val data =
            try {
                storageFile.openRead().use {
                    require(it.channel.size() in 28L..(ClientSettings.MAX_BYTES + 28L))
                    it.readBytes()
                }
            } catch (error: java.io.FileNotFoundException) {
                if (storageFile.baseFile.exists()) throw error
                return null
            }
        val cipher = Cipher.getInstance("AES/GCM/NoPadding")
        cipher.init(Cipher.DECRYPT_MODE, key(false, alias), GCMParameterSpec(128, data, 0, 12))
        if (purpose != null) cipher.updateAAD(purpose.toByteArray())
        return cipher.doFinal(data, 12, data.size - 12)
    }

    /** Записать зашифрованные данные с атомарной заменой файла. */
    private fun encrypt(
        storageFile: AtomicFile,
        alias: String,
        purpose: String?,
        plain: ByteArray,
    ) {
        require(plain.size <= ClientSettings.MAX_BYTES)
        val cipher = Cipher.getInstance("AES/GCM/NoPadding")
        cipher.init(Cipher.ENCRYPT_MODE, key(true, alias))
        if (purpose != null) cipher.updateAAD(purpose.toByteArray())
        val encrypted = cipher.doFinal(plain)
        check(cipher.iv.size == 12)
        val stream = storageFile.startWrite()
        try {
            stream.write(cipher.iv)
            stream.write(encrypted)
            storageFile.finishWrite(stream)
        } catch (error: Exception) {
            storageFile.failWrite(stream)
            throw error
        }
    }

    /** Общая ссылка на дневные агрегаты службы и интерфейса. */
    private var archive: TrafficArchive? = null

    /** Открыть зашифрованный архив независимо от импорта профилей и правил. */
    @Synchronized
    internal fun traffic(context: Context): TrafficArchive {
        return archive ?: openArchive(context.applicationContext).also { archive = it }
    }

    /** Открыть новый экземпляр для чтения ранее сохранённых дней без общего кеша. */
    internal fun openArchive(context: Context): TrafficArchive {
        val root = File(context.noBackupFilesDir, "traffic")
        val keyName = "relative.traffic.v1"
        /** Связать дату с отдельным атомарно заменяемым файлом архива. */
        fun dayFile(day: LocalDate) = AtomicFile(File(root, "$day.bin"))
        return TrafficArchive(
            { day -> decrypt(dayFile(day), keyName, day.toString()) },
            { day, bytes -> encrypt(dayFile(day), keyName, day.toString(), bytes) },
        )
    }

    /**
     * Удалить локальные настройки и ключ приложения.
     *
     * @param context Контекст приложения.
     */
    @Synchronized
    fun reset(context: Context) {
        file(context).delete()
        KeyStore.getInstance("AndroidKeyStore").apply {
            load(null)
            deleteEntry(ALIAS)
        }
    }
}
