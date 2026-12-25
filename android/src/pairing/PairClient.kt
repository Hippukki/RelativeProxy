// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import java.io.DataInputStream
import java.net.Inet4Address
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.Socket
import java.security.MessageDigest
import java.security.cert.CertificateException
import java.security.cert.X509Certificate
import java.util.Base64
import javax.net.ssl.*

/**
 * Клиент одноразовой передачи данных с Desktop.
 *
 * @property socket Сокет обмена с компьютером.
 */
class PairClient(private val socket: Socket = Socket()) : AutoCloseable {
    /** Закрыть соединение с компьютером. */
    override fun close() = socket.close()

    /**
     * Проверить приглашение и принять данные после согласия на ПК.
     *
     * @param qr Содержимое QR-кода RP1.
     * @param compare Обработчик кода для сверки на обоих экранах.
     * @return Проверенные данные для предварительного просмотра.
     */
    fun receive(qr: String, compare: (String) -> Unit): BundleV1 =
        exchange(qr, "RP1", compare) { text ->
            BundleV1.read(text).also { require(it.profiles.isNotEmpty() || it.rules != null) }
        }

    /** Проверить совпадение версии приглашения и пакета перед подтверждением доставки. */
    internal fun receiveTransfer(qr: String, compare: (String) -> Unit): TransferBundle =
        if (qr.startsWith("RP2|")) exchange(qr, "RP2", compare, TransferBundle::read)
        else TransferBundle.compatible(receive(qr, compare))

    /**
     * Обоим форматам требуются локальный адрес, проверенный сертификат, билет и согласие
     * компьютера.
     */
    private fun <T> exchange(
        qr: String,
        protocol: String,
        compare: (String) -> Unit,
        decode: (String) -> T,
    ): T {
        require(qr.length in 96..128)
        val fields = qr.split('|')
        require(
            fields.size == 5 &&
                fields[0] == protocol &&
                fields[1].matches(Regex("[0-9]{1,3}(\\.[0-9]{1,3}){3}"))
        )
        val ip = InetAddress.getByName(fields[1])
        require(ip is Inet4Address && ip.isSiteLocalAddress && ip.hostAddress == fields[1])
        val port = fields[2].toInt()
        require(port in 1024..65535)
        val pin = Base64.getDecoder().decode(fields[3])
        val token = Base64.getDecoder().decode(fields[4])
        require(pin.size == 32 && token.size == 32)
        val ctx = tlsContext(pin)
        socket.connect(InetSocketAddress(ip, port), 6500)
        socket.soTimeout = 8500
        (ctx.socketFactory.createSocket(socket, ip.hostAddress, port, true) as SSLSocket).use { tls
            ->
            tls.enabledProtocols = arrayOf("TLSv1.2")
            tls.startHandshake()
            val out = tls.outputStream
            try {
                out.write(token)
                out.flush()
            } finally {
                token.fill(0)
            }
            val input = DataInputStream(tls.inputStream)
            require(input.readInt() == 6)
            val code = ByteArray(6).also { input.readFully(it) }.toString(Charsets.US_ASCII)
            require(code.matches(Regex("[0-9]{6}")))
            compare(code)
            tls.soTimeout = 121000
            val data = readBundle(input, decode)
            out.write(1)
            out.flush()
            return data
        }
    }

    /**
     * Прочитать и проверить пакет в пределах допустимого размера.
     *
     * @param input Защищённый входной поток.
     * @param decode Проверка формата, выбранного в приглашении.
     * @return Профили или правила для импорта.
     */
    private fun <T> readBundle(input: DataInputStream, decode: (String) -> T): T {
        val length = input.readInt()
        require(length in 1..524288)
        val bytes = ByteArray(length)
        try {
            input.readFully(bytes)
            return decode(bytes.toString(Charsets.UTF_8))
        } finally {
            bytes.fill(0)
        }
    }

    /**
     * Настроить проверку сертификата по отпечатку из приглашения.
     *
     * @param pin Ожидаемый отпечаток SHA-256.
     * @return Контекст TLS для одного обмена.
     */
    private fun tlsContext(pin: ByteArray): SSLContext {
        val trust =
            object : X509TrustManager {
                /**
                 * Запросить список доверенных центров.
                 *
                 * @return Пустой массив при проверке по отпечатку.
                 */
                override fun getAcceptedIssuers(): Array<X509Certificate> = emptyArray()

                /**
                 * Отклонить проверку клиентского сертификата.
                 *
                 * @param chain Цепочка сертификатов.
                 * @param authType Метод аутентификации.
                 */
                override fun checkClientTrusted(chain: Array<X509Certificate>, authType: String) {
                    throw CertificateException()
                }

                /**
                 * Сверить отпечаток и срок действия сертификата сервера.
                 *
                 * @param chain Цепочка сертификатов сервера.
                 * @param authType Метод аутентификации.
                 */
                override fun checkServerTrusted(chain: Array<X509Certificate>, authType: String) {
                    val cert = chain.firstOrNull() ?: throw CertificateException()
                    if (
                        !MessageDigest.isEqual(
                            pin,
                            MessageDigest.getInstance("SHA-256").digest(cert.encoded),
                        )
                    )
                        throw CertificateException()
                    cert.checkValidity()
                }
            }
        val ctx = SSLContext.getInstance("TLS")
        ctx.init(null, arrayOf(trust), null)
        return ctx
    }
}
