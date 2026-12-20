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

class PairClient(private val socket: Socket = Socket()) : AutoCloseable {
    override fun close() = socket.close()

    fun receive(qr: String, compare: (String) -> Unit): BundleV1 {
        require(qr.length in 96..128)
        val f = qr.split('|')
        require(f.size == 5 && f[0] == "RP1" && f[1].matches(Regex("[0-9]{1,3}(\\.[0-9]{1,3}){3}")))
        val ip = InetAddress.getByName(f[1])
        require(ip is Inet4Address && ip.isSiteLocalAddress && ip.hostAddress == f[1])
        val port = f[2].toInt()
        require(port in 1024..65535)
        val pin = Base64.getDecoder().decode(f[3])
        val token = Base64.getDecoder().decode(f[4])
        require(pin.size == 32 && token.size == 32)
        val trust =
            object : X509TrustManager {
                override fun getAcceptedIssuers(): Array<X509Certificate> = emptyArray()

                override fun checkClientTrusted(chain: Array<X509Certificate>, authType: String) {
                    throw CertificateException()
                }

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
            val n = input.readInt()
            require(n in 1..524288)
            val bytes = ByteArray(n)
            try {
                input.readFully(bytes)
                val data = BundleV1.read(bytes.toString(Charsets.UTF_8))
                require(data.profiles.isNotEmpty() || data.rules != null)
                out.write(1)
                out.flush()
                return data
            } finally {
                bytes.fill(0)
            }
        }
    }
}
