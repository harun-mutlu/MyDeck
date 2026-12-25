package app.mydeck

import java.io.File
import java.io.IOException
import java.io.InputStream
import java.net.InetSocketAddress
import java.net.Socket
import java.security.MessageDigest
import java.security.SecureRandom
import java.security.cert.CertificateException
import java.security.cert.X509Certificate
import javax.net.ssl.SSLContext
import javax.net.ssl.SSLSocket
import javax.net.ssl.X509TrustManager

/**
 * Bilgisayarla şifreli bağlantı. İnternet sitelerindeki gibi bir onay kurumu yok; tablet, eşleşirken
 * gördüğü bilgisayar kimliğinin parmak izini saklar ve sonra yalnızca onu kabul eder.
 */
object SecureLink {
    class WrongComputer : IOException("bilgisayarın kimliği tutmuyor")

    class Link(val raw: Socket, val tls: SSLSocket, val fingerprint: String)

    /** Dosya indirmek için son bağlanılan bilgisayar ve bu tabletin anahtarı. */
    class Target(val host: String, val port: Int, val pin: String, val id: String, val key: String)

    @Volatile var target: Target? = null

    /** [pin] boşsa eşleşme yapılıyordur; o zaman kimliği iki ekrandaki kod doğrular. */
    fun open(raw: Socket, host: String, port: Int, pin: String?): Link {
        val ctx = SSLContext.getInstance("TLS")
        ctx.init(null, arrayOf(PinTrust(pin)), null)
        val tls = ctx.socketFactory.createSocket(raw, host, port, true) as SSLSocket
        tls.enabledProtocols = arrayOf("TLSv1.2")
        tls.soTimeout = raw.soTimeout
        val seen = try {
            tls.startHandshake()
            fingerprint(tls.session.peerCertificates[0].encoded)
        } catch (e: Exception) {
            if (generateSequence<Throwable>(e) { it.cause }.take(8).any { it is PinMismatch }) throw WrongComputer()
            throw if (e is IOException) e else IOException(e)
        }
        // Güvenlik denetimi bazı Android sürümlerinde atlanabiliyor; bir şey göndermeden önce burada da bakılır.
        if (pin != null && !pin.equals(seen, ignoreCase = true)) throw WrongComputer()
        return Link(raw, tls, seen)
    }

    /** Şifreli bağlantıdan dosya indirir. [sha256] verilmişse dosya ona uymak zorunda. */
    fun download(name: String, to: File, sha256: String? = null, progress: (Long, Long) -> Unit = { _, _ -> }) {
        val t = target ?: throw IOException("eşleşme yok")
        Socket().use { raw ->
            raw.connect(InetSocketAddress(t.host, t.port), 5000)
            raw.soTimeout = 20000
            val tls = open(raw, t.host, t.port, t.pin).tls
            val ask = "{\"t\":\"get\",\"id\":${quote(t.id)},\"key\":${quote(t.key)},\"name\":${quote(name)}}\n"
            tls.outputStream.apply { write(ask.toByteArray(Charsets.UTF_8)); flush() }
            val input = tls.inputStream
            val total = Regex("\"len\":(-?\\d+)").find(header(input))?.groupValues?.get(1)?.toLong() ?: -1
            if (total < 0) throw IOException("dosya verilmedi")
            val md = MessageDigest.getInstance("SHA-256")
            var done = 0L
            to.outputStream().use { out ->
                val buf = ByteArray(64 * 1024)
                while (done < total) {
                    val n = input.read(buf, 0, minOf(buf.size.toLong(), total - done).toInt())
                    if (n < 0) throw IOException("eksik indirme")
                    out.write(buf, 0, n)
                    md.update(buf, 0, n)
                    done += n
                    progress(done, total)
                }
            }
            if (sha256 != null && !hex(md.digest()).equals(sha256, ignoreCase = true)) {
                to.delete()
                throw IOException("dosyanın parmak izi tutmuyor")
            }
        }
    }

    private fun header(input: InputStream): String {
        val sb = StringBuilder()
        while (sb.length < 200) {
            val b = input.read()
            if (b < 0) throw IOException("bağlantı kapandı")
            if (b == '\n'.code) return sb.toString()
            sb.append(b.toChar())
        }
        throw IOException("beklenmeyen yanıt")
    }

    private fun quote(s: String) = "\"" + s.replace("\\", "\\\\").replace("\"", "\\\"") + "\""

    fun random(): ByteArray = ByteArray(32).also { SecureRandom().nextBytes(it) }

    fun sha256(b: ByteArray): ByteArray = MessageDigest.getInstance("SHA-256").digest(b)

    fun fingerprint(cert: ByteArray): String = hex(sha256(cert))

    /** İki ekranda görünen kod. Bilgisayardaki Pairing.Code ile aynı hesabı yapmalı. */
    fun code(fingerprint: String, tabletNonce: ByteArray, pcNonce: ByteArray): String {
        val h = sha256("mydeck-pair-1".toByteArray(Charsets.US_ASCII) + unhex(fingerprint)!! + tabletNonce + pcNonce)
        var n = 0L
        for (i in 0..3) n = (n shl 8) or (h[i].toLong() and 0xFF)
        return (n % 1_000_000).toString().padStart(6, '0')
    }

    fun hex(b: ByteArray): String {
        val d = "0123456789abcdef"
        return buildString(b.size * 2) { for (x in b) { append(d[x.toInt() shr 4 and 15]); append(d[x.toInt() and 15]) } }
    }

    fun unhex(s: String): ByteArray? {
        if (s.length != 64) return null
        return try { ByteArray(32) { s.substring(it * 2, it * 2 + 2).toInt(16).toByte() } } catch (_: NumberFormatException) { null }
    }

    private class PinMismatch : CertificateException("bilgisayarın kimliği tutmuyor")

    private class PinTrust(private val pin: String?) : X509TrustManager {
        override fun checkClientTrusted(chain: Array<X509Certificate>, authType: String) = throw CertificateException()
        override fun checkServerTrusted(chain: Array<X509Certificate>, authType: String) {
            if (pin != null && !pin.equals(fingerprint(chain[0].encoded), ignoreCase = true)) throw PinMismatch()
        }
        override fun getAcceptedIssuers(): Array<X509Certificate> = emptyArray()
    }
}
