// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import java.security.MessageDigest

/**
 * Проверенный текст V2Fly и диапазоны условий. Хосты не хранятся как отдельные объекты до выбора.
 */
internal class V2FlyRelease(val tag: String, bytes: ByteArray, digest: String) {
    /** Единственный экземпляр полного текста на время работы с этим выпуском. */
    private val text: String

    /** Смещения по исходному имени, включая широкие категории. */
    val sets: Map<String, V2FlySet>

    init {
        require(validTag(tag) && bytes.size <= MAX_BYTES && digest(bytes) == digest)
        text = bytes.decodeToString(throwOnInvalidSequence = true)
        sets = index()
    }

    /** Проверяем длины, синтаксис и типы во всём выпуске до его публикации. */
    private fun index(): Map<String, V2FlySet> {
        val cursor = Cursor(0)
        require(cursor.line() == "lists:")
        val entries = linkedMapOf<String, V2FlySet>()
        var total = 0
        while (cursor.offset < text.length) {
            val name = cursor.quoted("  - name: \"")
            require(entries.size < 4096 && name.matches(sourceName) && name !in entries)
            val length = cursor.line()
            require(length.startsWith("    length: "))
            val count = length.substring(12).also { require(it.all { c -> c in '0'..'9' }) }.toInt()
            require(count in 1..65536)
            total += count
            require(total <= 250000 && cursor.line() == "    rules:")
            val start = cursor.offset
            var unsupported = 0
            repeat(count) { if (cursor.condition() == null) unsupported++ }
            entries[name] = V2FlySet(name, start, count, unsupported)
        }
        require(entries.isNotEmpty())
        return entries
    }

    /** Повторы с разными атрибутами не создают повторных маршрутов. */
    fun rules(entry: V2FlySet): Sequence<String> =
        sequence {
                val cursor = Cursor(entry.offset)
                repeat(entry.count) { cursor.condition()?.let { yield(it) } }
            }
            .distinct()

    /** Независимая позиция чтения при одновременном просмотре и сравнении. */
    private inner class Cursor(var offset: Int) {
        /** В сгенерированном документе одна запись занимает ровно одну строку. */
        fun line(): String {
            val end = text.indexOf('\n', offset).let { if (it < 0) text.length else it }
            require(end - offset in 1..4096)
            val line = text.substring(offset, end)
            offset = end + 1
            return line
        }

        /** Принимаем только форму, которую выдаёт генератор V2Fly. */
        fun quoted(prefix: String): String {
            val line = line()
            require(
                line.startsWith(prefix) && line.length > prefix.length + 1 && line.endsWith('"')
            )
            return line.substring(prefix.length, line.lastIndex)
        }

        /** Условия regexp и keyword учитываем как ограничение без исполнения сетевых выражений. */
        fun condition(): String? {
            val raw = quoted("      - \"")
            val colon = raw.indexOf(':')
            require(colon in 1 until raw.lastIndex)
            when (raw.substring(0, colon)) {
                "regexp",
                "keyword" -> return null
                "domain",
                "full" -> Unit
                else -> error("Неизвестный тип V2Fly")
            }
            val suffix = raw.indexOf(':', colon + 1)
            if (suffix >= 0) require(attributes.matches(raw.substring(suffix)))
            val rule = if (suffix >= 0) raw.substring(0, suffix) else raw
            val host = rule.substring(colon + 1)
            if (host == "localhost" || host.endsWith(".localhost")) return null
            require(validHost(host))
            return rule
        }
    }

    companion object {
        /** Верхняя граница сетевого и дискового снимка без распаковки. */
        const val MAX_BYTES = 8 * 1024 * 1024
        /** Алфавит опубликованных тегов наборов. */
        private val sourceName = Regex("[a-z0-9!-]{1,64}")
        /** Сохранённые в выпуске атрибуты после фильтрации включений. */
        private val attributes = Regex(":@[a-z0-9!-]+(?:,@[a-z0-9!-]+)*")
        /** Числовой тег официального выпуска. */
        private val release = Regex("[0-9]{14}")

        /** Версия входит в имя файла и URL загрузки. */
        fun validTag(tag: String) = release.matches(tag)

        /** Сумма исходных байтов до декодирования. */
        fun digest(bytes: ByteArray) =
            MessageDigest.getInstance("SHA-256").digest(bytes).joinToString("") {
                "%02x".format(it)
            }

        /** Поддерживает одноуровневые суффиксы без расширения синтаксиса обычных сайтов. */
        fun validHost(host: String): Boolean {
            if (host.length !in 1..253 || host == "localhost" || host.endsWith(".localhost"))
                return false
            var length = 0
            var numeric = true
            var previous = '.'
            for (symbol in host) {
                if (symbol == '.') {
                    if (length == 0 || previous == '-') return false
                    length = 0
                    numeric = true
                } else {
                    val digit = symbol in '0'..'9'
                    if (!digit && symbol !in 'a'..'z' && !(symbol == '-' && length > 0))
                        return false
                    numeric = numeric && digit
                    if (++length > 63) return false
                }
                previous = symbol
            }
            return !numeric && previous != '-'
        }
    }
}
