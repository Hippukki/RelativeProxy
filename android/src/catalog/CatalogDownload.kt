// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import java.io.ByteArrayOutputStream
import java.net.URI
import java.util.concurrent.TimeUnit
import javax.net.ssl.HttpsURLConnection
import org.json.JSONObject

/** Получает один и тот же публичный файл через обычный маршрут устройства. */
internal object CatalogDownload {
    /** Единственный источник сведений о публичном выпуске. */
    const val LATEST = "https://api.github.com/repos/v2fly/domain-list-community/releases/latest"
    /** Раскрытый список с типами и признаками. */
    private const val ASSET = "dlc.dat_plain.yml"
    /** Допустимые узлы перенаправления GitHub. */
    private val hosts =
        setOf("github.com", "release-assets.githubusercontent.com", "objects.githubusercontent.com")

    /** Проверяем тег до скачивания самого файла и сверяем обе опубликованные суммы. */
    fun read(
        current: String,
        rejected: String,
        fetch: (String, Int) -> ByteArray,
    ): Pair<V2FlyRelease, ByteArray>? {
        val release =
            JSONObject(fetch(LATEST, 128 * 1024).decodeToString(throwOnInvalidSequence = true))
        val tag = release.str("tag_name")
        require(
            V2FlyRelease.validTag(tag) &&
                !release.getBoolean("draft") &&
                !release.getBoolean("prerelease") &&
                tag >= current
        )
        if (tag == current || tag <= rejected) return null
        val root = "https://github.com/v2fly/domain-list-community/releases/download/$tag/"
        val assets = release.getJSONArray("assets").readItems(128) { this }
        fun download(name: String, maximum: Int): ByteArray {
            val asset = assets.single { it.str("name") == name }
            val size = asset.getInt("size")
            require(asset.str("browser_download_url") == root + name && size in 1..maximum)
            val content = fetch(root + name, size)
            val digest = asset.nullableText("digest")
            require(
                content.size == size &&
                    (digest == null || digest == "sha256:" + V2FlyRelease.digest(content))
            )
            return content
        }
        val sum = download("$ASSET.sha256sum", 256).decodeToString()
        require(sum.matches(Regex("[a-f0-9]{64} [ *]dlc\\.dat_plain\\.yml\\r?\\n?")))
        val bytes = download(ASSET, V2FlyRelease.MAX_BYTES)
        return V2FlyRelease(tag, bytes, sum.take(64)) to bytes
    }

    /** Одна граница времени для API, файла проверки и данных. */
    fun check(current: String, rejected: String): Pair<V2FlyRelease, ByteArray>? {
        val deadline = System.nanoTime() + TimeUnit.SECONDS.toNanos(45)
        return read(current, rejected) { url, limit -> get(url, limit, deadline) }
    }

    /** Не привязываем сокет к отдельной сети и не вызываем VpnService.protect. */
    private fun get(address: String, limit: Int, deadline: Long): ByteArray {
        var url = URI(address).toURL()
        fun remaining(): Int {
            val millis = TimeUnit.NANOSECONDS.toMillis(deadline - System.nanoTime())
            require(millis > 0)
            return minOf(millis, 10000).toInt()
        }
        repeat(4) {
            val connection = url.openConnection() as HttpsURLConnection
            try {
                connection.instanceFollowRedirects = false
                connection.useCaches = false
                connection.connectTimeout = remaining()
                connection.readTimeout = remaining()
                connection.setRequestProperty("User-Agent", "RelativeProxy-Catalog/1")
                connection.setRequestProperty("Accept-Encoding", "identity")
                val status = connection.responseCode
                if (status in 300..399) {
                    url =
                        url.toURI()
                            .resolve(requireNotNull(connection.getHeaderField("Location")))
                            .toURL()
                    require(
                        url.protocol == "https" &&
                            url.host in hosts &&
                            url.userInfo == null &&
                            url.port in listOf(-1, 443)
                    )
                    return@repeat
                }
                require(status == 200 && connection.contentLengthLong <= limit)
                connection.inputStream.use { input ->
                    val output = ByteArrayOutputStream(limit)
                    val buffer = ByteArray(16384)
                    while (true) {
                        remaining()
                        val size = input.read(buffer)
                        if (size < 0) break
                        require(output.size() + size <= limit)
                        output.write(buffer, 0, size)
                    }
                    return output.toByteArray()
                }
            } finally {
                connection.disconnect()
            }
        }
        error("Слишком много перенаправлений")
    }
}
