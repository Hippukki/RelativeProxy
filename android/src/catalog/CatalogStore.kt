// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import java.io.File
import java.io.FileOutputStream
import java.nio.file.Files
import java.nio.file.StandardCopyOption
import org.json.JSONObject

/**
 * Публичные выпуски и расписание в отдельном каталоге. У хранилища нет доступа к настройкам VPN.
 *
 * @property folder Каталог внутри noBackupFilesDir.
 * @property metadata Локальные имена и сведения о стартовом файле.
 * @param seed Чтение ресурса APK или тестового снимка.
 */
internal class CatalogStore(
    private val folder: File,
    private val metadata: JSONObject,
    seed: () -> ByteArray,
) {
    /** Не декодируем встроенный файл при наличии рабочего кэша. */
    private val bundled by lazy {
        CatalogDirectory(
            V2FlyRelease(metadata.str("seed"), seed(), metadata.str("sha256")),
            metadata,
        )
    }

    /** Синхронизация смены версии, без сетевых операций под блокировкой. */
    private val lock = Any()
    /** Только проверенные имена внутри выделенной директории. */
    private val keyPattern = Regex("[0-9]{14}-[a-f0-9]{64}")
    /** Публикуется одной заменой после записи файлов. */
    @Volatile private var state = JSONObject()
    /** Загруженный индекс, доступный редакторам во время сетевой проверки. */
    @Volatile private var index: CatalogDirectory? = null
    /** Ближайшая попытка при отказе диска, когда нельзя обновить расписание. */
    private var retry = 0L

    /** Последний результат или сообщение о недоступном диске. */
    @Volatile
    var result = "Проверок пока не было"
        private set

    /** Защита от одновременных ручных и фоновых попыток. */
    @Volatile
    var busy = false
        private set

    /** Ежесуточная проверка включена по умолчанию. */
    val auto
        get() = state.optBoolean("auto", true)

    /** Последняя успешная проверка в секундах UTC. */
    val success
        get() = state.optLong("success", 0)

    /** Есть предыдущий снимок поиска. */
    val canRollback
        get() = state.has("previous")

    /** Решение об отказе относится только к текущей версии. */
    val dismissed
        get() = state.optString("dismissed") == index?.release?.tag

    /** Показания счётчика и задержки не требуют повторного сравнения доменов. */
    @Volatile private var review: Triple<String, String, String?>? = null

    /** Прежний клиент сохранял все шесть наборов. Пользовательские файлы не сокращаем. */
    fun migrate(data: ClientSettings): ClientSettings {
        val text = data.catalog ?: return data
        if ("\"localVersion\"" in text) return data
        val bytes = text.replace("\r\n", "\n").trim().toByteArray()
        if (V2FlyRelease.digest(bytes) != metadata.str("legacySha256")) return data
        val legacy = ServiceCatalog.read(text)
        val used = ServiceCatalog.used(data)
        return data.copy(catalog = legacy.pack(legacy.services.filter { it.id in used }))
    }

    /** Проверяем предложение только по загруженному индексу. */
    fun notice(data: ClientSettings): String? {
        val current = index ?: return null
        if (data.catalog == null || dismissed) return null
        val known = review
        if (known != null && known.first == data.revision && known.second == current.release.tag)
            return known.third
        val message =
            try {
                current.propose(data).notice
            } catch (_: DisplayIssue) {
                "Проверьте ограничения выбранных наборов."
            }
        review = Triple(data.revision, current.release.tag, message)
        return message
    }

    /** Индекс запрашивается в фоне или при открытии редактора. Само подключение его не читает. */
    val directory: CatalogDirectory
        get() = index ?: synchronized(lock) { index ?: load().also { index = it } }

    /** Сверяем локальную копию до публикации при каждом перезапуске процесса. */
    private fun open(key: String): CatalogDirectory {
        if (key.isEmpty()) return bundled
        require(keyPattern.matches(key))
        val file = File(folder, "$key.yml")
        require(file.length() in 1..V2FlyRelease.MAX_BYTES.toLong())
        return CatalogDirectory(
            V2FlyRelease(key.take(14), file.readBytes(), key.substring(15)),
            metadata,
        )
    }

    /** При повреждении кэша используем старый выпуск или встроенную версию. */
    private fun load(): CatalogDirectory {
        try {
            val file = File(folder, "state.json")
            if (file.exists()) {
                require(file.length() in 1..8192)
                val saved = JSONObject(file.readText())
                require(
                    saved.integer("attempt") >= 0 && (saved.optionalNumber("success") ?: 0) >= 0
                )
                state = saved
            }
            result = state.optString("result", "Проверок пока не было")
            return open(state.optString("current"))
        } catch (_: Exception) {
            var key = state.optString("previous")
            val previous =
                try {
                    open(key)
                } catch (_: Exception) {
                    key = ""
                    bundled
                }
            state.put("current", key).put("attempt", 0).remove("previous")
            result = "Кэш недоступен. Открыта резервная версия."
            return previous
        }
    }

    /** Недописанный файл не меняет указатель на последнюю корректную версию. */
    private fun write(name: String, bytes: ByteArray) {
        folder.mkdirs()
        val temp = File(folder, "$name.tmp")
        try {
            FileOutputStream(temp).use {
                it.write(bytes)
                it.fd.sync()
            }
            Files.move(
                temp.toPath(),
                File(folder, name).toPath(),
                StandardCopyOption.ATOMIC_MOVE,
                StandardCopyOption.REPLACE_EXISTING,
            )
        } finally {
            temp.delete()
        }
    }

    /** Публикуем копию состояния только после успешной записи. */
    private fun commit(next: JSONObject) {
        if (!next.has("attempt")) next.put("attempt", 0)
        write("state.json", next.toString().toByteArray())
        state = next
        result = state.optString("result", "Проверок пока не было")
    }

    /** Переключатель и отказ от конкретного предложения переживают перезапуск. */
    fun configure(auto: Boolean? = null, dismiss: String? = null) =
        synchronized(lock) {
            if (index == null) index = load()
            val next = JSONObject(state.toString())
            if (auto != null) next.put("auto", auto)
            if (dismiss != null) next.put("dismissed", dismiss)
            commit(next)
        }

    /** Откат поиска не заменяет закреплённые условия в настройках. */
    fun rollback() =
        synchronized(lock) {
            check(!busy && canRollback)
            val previous = open(state.str("previous"))
            val next = JSONObject(state.toString())
            next.put("rejected", directory.release.tag)
            next.put("current", state.str("previous")).remove("previous")
            next.put("result", "Поиск возвращён к предыдущему выпуску.")
            commit(next)
            index = previous
        }

    /** Раз в сутки, после ошибки через час, вручную не чаще раза за 30 секунд. */
    private fun due(now: Long, manual: Boolean): Boolean {
        val last = state.optLong("attempt", 0)
        val interval =
            when {
                manual -> 30
                last > success -> 3600
                else -> 86400
            }
        return !busy &&
            (manual || auto) &&
            now >= retry &&
            (last == 0L || last > now || now - last >= interval)
    }

    /** Транспорт можно подменить локальными выпусками в автономных тестах. */
    fun refresh(now: Long, manual: Boolean, fetch: ((String, Int) -> ByteArray)? = null): Boolean {
        val current =
            synchronized(lock) {
                val loaded = directory
                if (!due(now, manual)) return false
                busy = true
                loaded
            }
        try {
            val rejected = state.optString("rejected")
            val download =
                if (fetch == null) CatalogDownload.check(current.release.tag, rejected)
                else CatalogDownload.read(current.release.tag, rejected, fetch)
            val candidate = download?.let { CatalogDirectory(it.first, metadata) }
            synchronized(lock) {
                if (!manual && !auto) return false
                val next = JSONObject(state.toString())
                next.put("attempt", now).put("success", now).put("result", "Новых выпусков нет")
                if (candidate != null) {
                    val bytes = download.second
                    val key = candidate.release.tag + "-" + V2FlyRelease.digest(bytes)
                    write("$key.yml", bytes)
                    next.put("previous", state.optString("current")).put("current", key)
                    next.put("result", "Получен выпуск " + candidate.release.tag)
                }
                commit(next)
                if (candidate != null) index = candidate
                cleanup()
            }
        } catch (_: Exception) {
            synchronized(lock) {
                val next = JSONObject(state.toString())
                next
                    .put("attempt", now)
                    .put("result", "Не удалось проверить выпуск. Сохранена рабочая версия.")
                try {
                    commit(next)
                } catch (_: Exception) {
                    retry = now + 3600
                    result = "Не удалось записать каталог. Проверьте место на диске."
                }
            }
        } finally {
            busy = false
        }
        return true
    }

    /** Удаляем только собственные файлы после фиксации обеих рабочих версий. */
    private fun cleanup() {
        val keep = setOf(state.optString("current"), state.optString("previous"))
        for (file in folder.listFiles().orEmpty()) {
            val key = file.nameWithoutExtension
            if (file.extension == "yml" && keyPattern.matches(key) && key !in keep) file.delete()
        }
    }
}
