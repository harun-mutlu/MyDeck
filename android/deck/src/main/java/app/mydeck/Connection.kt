package app.mydeck

import android.content.Context
import android.net.wifi.WifiManager
import android.os.Handler
import android.os.Looper
import android.os.SystemClock
import org.json.JSONObject
import java.io.BufferedReader
import java.io.InputStreamReader
import java.io.OutputStreamWriter
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.Socket
import java.net.SocketTimeoutException
import java.util.concurrent.Executors

class Connection(
    private val context: Context,
    private val hello: () -> JSONObject,
    private val listener: Listener,
) {
    interface Listener {
        fun onStatus(state: State, detail: String)
        fun onPairCode(code: String)
        fun onLayout(layout: Layout)
        fun onToast(text: String)
        fun onCard(tile: String, button: Int, row: String?, ok: Boolean)
        fun onState(states: JSONObject)
        fun onUpdate(sha256: String) {}

        fun onLayoutJson(json: String) {}

        fun onScreen(pcIdle: Boolean) {}

        fun onGoto(pageId: String?, back: Boolean) {}
    }

    enum class State { SEARCHING, CONNECTING, PAIRING, CONNECTED, DENIED, WRONG_PC }

    companion object {
        const val PORT = 47801
        const val DISCOVERY = 47800
    }

    private val main = Handler(Looper.getMainLooper())
    private val writer = Executors.newSingleThreadExecutor()
    private val prefs = context.getSharedPreferences("mydeck", Context.MODE_PRIVATE)

    @Volatile private var running = false
    @Volatile private var token = Any()
    @Volatile private var socket: Socket? = null
    @Volatile private var out: OutputStreamWriter? = null
    private var thread: Thread? = null
    private val guard = WifiGuard(context)

    /** Eşleşirken kullanıcının "kodlar aynı" yanıtı; yalnızca o anki bağlantıya aittir. */
    @Volatile private var pairing: Pairing? = null
    @Volatile private var refused = false
    private class Pairing(val pin: String) { @Volatile var agreed = false }

    /** Kimliği tutmayan bilgisayarlar. Ağdaki sahte biri asıl bilgisayarın bulunmasını engellemesin diye bir süre atlanır. */
    private val wrong = java.util.concurrent.ConcurrentHashMap<String, Long>()
    @Volatile private var sawWrong = false

    init {
        // Eski sürümün anahtarı ağdan şifresiz geçmişti; artık kullanılmaz.
        if (prefs.contains("key")) prefs.edit().remove("key").apply()
    }

    /** Kullanıcı iki ekrandaki kodu karşılaştırdı. */
    fun answerPairing(same: Boolean) {
        val p = pairing ?: return
        if (same) { p.agreed = true; send(JSONObject().put("t", "pairok")) }
        else { pairing = null; refused = true; send(JSONObject().put("t", "pairno")) }
    }

    /** Kayıtlı bilgisayarı unutur; sıradaki bağlantı baştan eşleşir. */
    fun forgetComputer() {
        prefs.edit().remove("pin").remove("deviceKey").apply()
        SecureLink.target = null
        wrong.clear()
        sawWrong = false
        closeQuietly()
        thread?.interrupt()
    }

    private fun skipped(host: String): Boolean {
        val until = wrong[host] ?: return false
        if (SystemClock.elapsedRealtime() < until) return true
        wrong.remove(host)
        return false
    }

    fun start() {
        if (running) return
        running = true
        val my = Any()
        token = my
        thread = Thread({ loop(my) }, "mydeck-net").apply { isDaemon = true; start() }
    }

    fun stop() {
        running = false
        try { socket?.close() } catch (_: Exception) {}
        thread?.interrupt()
    }

    fun send(msg: JSONObject) {
        val line = msg.toString() + "\n"
        writer.execute {
            try { out?.let { it.write(line); it.flush() } } catch (_: Exception) { closeQuietly() }
        }
    }

    private fun post(block: () -> Unit) = main.post { if (running) block() }

    private fun alive(my: Any) = running && my === token

    private fun loop(my: Any) {
        var backoff = 500L
        guard.recover()
        while (alive(my)) {
            if (sawWrong) post { listener.onStatus(State.WRONG_PC, "") }
            else post { listener.onStatus(State.SEARCHING, I18n.t("Looking for your computer…")) }
            val target = findServer()
            if (target == null) {
                guard.searching { alive(my) }
                sleep(backoff); backoff = (backoff * 2).coerceAtMost(4000); continue
            }
            if (!sawWrong) post { listener.onStatus(State.CONNECTING, I18n.t("Connecting · {0}", target.third)) }
            if (!alive(my)) break
            val denied = session(target.first, target.second, target.third, my)
            if (denied) {
                post { listener.onStatus(State.DENIED, I18n.t("The computer declined the pairing")) }
                sleep(10_000)
            } else sleep(400)
            backoff = 500L
            attempts = 0
        }
    }

    private var attempts = 0

    fun setManualHost(host: String?) {
        val h = host?.trim()?.ifEmpty { null }
        prefs.edit().putString("manual", h).apply()
        if (h != null) prefs.edit().putString("host", h).apply()
        closeQuietly()
        thread?.interrupt()
    }

    fun manualHost(): String? = prefs.getString("manual", null)

    private fun reachable(host: String, timeout: Int): Boolean = try {
        Socket().use { s -> s.connect(InetSocketAddress(host, PORT), timeout) }
        true
    } catch (_: Exception) { false }

    private fun findServer(): Triple<InetAddress, Int, String>? {
        val name = prefs.getString("hostName", "PC") ?: "PC"
        for (h in listOfNotNull(prefs.getString("manual", null), prefs.getString("host", null)).distinct()) {
            if (skipped(h)) continue
            if (reachable(h, 700)) return Triple(InetAddress.getByName(h), PORT, name)
        }
        broadcastSearch()?.let { return it }
        attempts++
        // Tam ağ taraması ağır bir iştir; bilgisayar saatlerce kapalıyken sürekli yapılırsa
        // modem tableti engelleyebiliyor ya da tabletin Wi-Fi'si takılabiliyor. Bu yüzden
        // yalnızca birkaç başarısız denemeden sonra ve en fazla 10 dakikada bir yapılır.
        val now = SystemClock.elapsedRealtime()
        if (attempts >= 3 && (lastScan == 0L || now - lastScan > SCAN_EVERY_MS)) {
            lastScan = now
            scanSubnet()?.let { return it }
        }
        return null
    }

    private var lastScan = 0L
    private val SCAN_EVERY_MS = 10 * 60_000L

    private fun wifiInfo(): Pair<Int, Int>? {
        val wifi = context.applicationContext.getSystemService(Context.WIFI_SERVICE) as WifiManager
        @Suppress("DEPRECATION")
        val dhcp = wifi.dhcpInfo ?: return null
        if (dhcp.ipAddress == 0) return null
        val mask = if (dhcp.netmask == 0) 0x00FFFFFF else dhcp.netmask
        return dhcp.ipAddress to mask
    }

    private fun toAddress(le: Int): InetAddress = InetAddress.getByAddress(
        byteArrayOf((le and 0xFF).toByte(), (le shr 8 and 0xFF).toByte(), (le shr 16 and 0xFF).toByte(), (le shr 24 and 0xFF).toByte()))

    private fun broadcastSearch(): Triple<InetAddress, Int, String>? {
        val wifi = context.applicationContext.getSystemService(Context.WIFI_SERVICE) as WifiManager
        val lock = wifi.createMulticastLock("mydeck").apply { setReferenceCounted(false) }
        val targets = mutableListOf(InetAddress.getByName("255.255.255.255"))
        wifiInfo()?.let { (ip, mask) -> targets.add(toAddress((ip and mask) or mask.inv())) }
        var sock: DatagramSocket? = null
        return try {
            lock.acquire()
            sock = try {
                DatagramSocket(null as java.net.SocketAddress?).apply { reuseAddress = true; bind(InetSocketAddress(DISCOVERY)) }
            } catch (_: Exception) { DatagramSocket() }
            sock.broadcast = true
            sock.soTimeout = 400
            val msg = "MYDECK?".toByteArray()
            val buf = ByteArray(256)
            // Bilgisayar 3 sn'de bir kendini duyurur; pencere bunu kaçırmayacak kadar uzun.
            val until = SystemClock.uptimeMillis() + 3500
            var nextSend = 0L
            while (SystemClock.uptimeMillis() < until) {
                if (SystemClock.uptimeMillis() >= nextSend) {
                    for (t in targets) try { sock.send(DatagramPacket(msg, msg.size, t, DISCOVERY)) } catch (_: Exception) {}
                    nextSend = SystemClock.uptimeMillis() + 800
                }
                try {
                    val p = DatagramPacket(buf, buf.size)
                    sock.receive(p)
                    val parts = String(p.data, 0, p.length, Charsets.UTF_8).trim().split(" ", limit = 3)
                    if (parts.size >= 2 && parts[0] == "MYDECK!" && !skipped(p.address.hostAddress ?: "")) {
                        val name = parts.getOrElse(2) { "PC" }
                        prefs.edit().putString("host", p.address.hostAddress).putString("hostName", name).apply()
                        return Triple(p.address, parts[1].toIntOrNull() ?: PORT, name)
                    }
                } catch (_: SocketTimeoutException) {}
            }
            null
        } catch (_: Exception) {
            null
        } finally {
            try { sock?.close() } catch (_: Exception) {}
            try { lock.release() } catch (_: Exception) {}
        }
    }

    private fun scanSubnet(): Triple<InetAddress, Int, String>? {
        val (ip, mask0) = wifiInfo() ?: return null
        val hostBits = Integer.bitCount(mask0.inv())
        val mask = if (hostBits > 10) 0x00FFFFFF else mask0
        val base = Integer.reverseBytes(ip and mask)
        val count = Integer.reverseBytes(mask.inv()).let { if (it <= 0) 255 else it }
        val self = Integer.reverseBytes(ip)
        val found = java.util.concurrent.atomic.AtomicReference<String?>(null)
        val pool = Executors.newFixedThreadPool(12)
        try {
            for (i in 1 until count) {
                val be = base + i
                if (be == self) continue
                pool.execute {
                    if (found.get() != null) return@execute
                    val host = "${be ushr 24 and 0xFF}.${be ushr 16 and 0xFF}.${be ushr 8 and 0xFF}.${be and 0xFF}"
                    if (!skipped(host) && reachable(host, 400)) found.compareAndSet(null, host)
                }
            }
            pool.shutdown()
            pool.awaitTermination(15, java.util.concurrent.TimeUnit.SECONDS)
        } catch (_: Exception) {
        } finally { pool.shutdownNow() }
        val host = found.get() ?: return null
        prefs.edit().putString("host", host).apply()
        return Triple(InetAddress.getByName(host), PORT, prefs.getString("hostName", "PC") ?: "PC")
    }

    private fun session(host: InetAddress, port: Int, name: String, my: Any): Boolean {
        var denied = false
        refused = false
        var reported = false
        val s = Socket()
        val addr = host.hostAddress ?: ""
        try {
            s.tcpNoDelay = true
            s.connect(InetSocketAddress(host, port), 1500)
            s.soTimeout = 7000
            socket = s
            val pin = prefs.getString("pin", null)
            val key = prefs.getString("deviceKey", null)
            val link = SecureLink.open(s, addr, port, pin)
            val w = OutputStreamWriter(link.tls.outputStream, Charsets.UTF_8)
            out = w
            val r = BufferedReader(InputStreamReader(link.tls.inputStream, Charsets.UTF_8), 64 * 1024)
            val nonce = SecureLink.random()
            val hi = hello().put("app", 3).put("commit", SecureLink.hex(SecureLink.sha256(nonce)))
            val id = hi.optString("id")
            // Anahtar yalnızca kimliği doğrulanmış bilgisayara gönderilir.
            if (pin != null && key != null) {
                hi.put("key", key)
                SecureLink.target = SecureLink.Target(addr, port, pin, id, key)
            }
            var trusted = pin != null
            var revealed = false
            send(hi)

            val pinger = Thread({
                var n = 0
                while (alive(my) && !s.isClosed) {
                    send(JSONObject().put("t", "ping").put("n", n++))
                    try { Thread.sleep(2000) } catch (_: InterruptedException) { break }
                }
            }, "mydeck-ping").apply { isDaemon = true; start() }

            while (alive(my)) {
                val line = r.readLine() ?: break
                val msg = try { JSONObject(line) } catch (_: Exception) { continue }

                val type = msg.optString("t")
                // Eşleşme bitene kadar karşıdaki herhangi biri olabilir; ondan kart da bilgi de kabul edilmez.
                if (!trusted && type != "pair" && type != "key" && type != "denied" && type != "toast") continue
                try { when (type) {
                    "pair" -> {
                        val theirs = SecureLink.unhex(msg.optString("n"))
                        if (theirs != null && !revealed) {
                            revealed = true
                            send(JSONObject().put("t", "reveal").put("n", SecureLink.hex(nonce)))
                            pairing = Pairing(link.fingerprint)
                            val code = SecureLink.code(link.fingerprint, nonce, theirs)
                            post { listener.onStatus(State.PAIRING, name); listener.onPairCode(code) }
                        }
                    }
                    "key" -> {
                        val k = msg.optString("k")
                        val p = pairing
                        // Tablette onaylanmadan gelen anahtar, sahte bir bilgisayardan olabilir.
                        if (p == null || !p.agreed || k.isEmpty()) break
                        prefs.edit().putString("pin", p.pin).putString("deviceKey", k).commit()
                        SecureLink.target = SecureLink.Target(addr, port, p.pin, id, k)
                        pairing = null
                        trusted = true
                    }
                    "layout" -> {
                        msg.optString("lang").takeIf { it == "tr" || it == "en" }?.let { I18n.lang = it }
                        val layout = Layout.parse(msg, android.content.res.Resources.getSystem().displayMetrics.density)
                        listener.onLayoutJson(line)
                        post { listener.onStatus(State.CONNECTED, name); listener.onLayout(layout) }
                        sawWrong = false
                        if (!reported) { reported = true; guard.connected()?.let { send(it) } }
                    }
                    "state" -> {
                        val st = msg.optJSONObject("s")
                        if (st != null) post { listener.onState(st) }
                    }
                    "toast" -> {
                        val text = msg.optString("text")
                        post { listener.onToast(text) }
                    }
                    "card" -> {
                        val row = if (msg.isNull("row")) null else msg.optString("row")
                        val id = msg.optString("tile")
                        val button = msg.optInt("b", -1)
                        val ok = msg.optBoolean("ok")
                        post { listener.onCard(id, button, row, ok) }
                    }
                    "screen" -> {
                        val idle = msg.optBoolean("idle")
                        post { listener.onScreen(idle) }
                    }
                    "sys" -> {
                        val sample = LiveStore.parseSample(msg)
                        post { LiveStore.apply(sample) }
                    }
                    "media" -> {
                        val m = MediaStore.parse(msg)
                        post { MediaStore.apply(m) }
                    }
                    "pv" -> {
                        val s = msg.optJSONObject("s")
                        if (s != null) { val m = PluginStore.parse(s); post { PluginStore.apply(m) } }
                    }
                    "wx" -> {
                        val w = WeatherStore.parse(msg)
                        post { WeatherStore.apply(w) }
                    }
                    "sysh" -> {
                        val h = LiveStore.parseHistory(msg)
                        post { LiveStore.apply(h) }
                    }
                    "update" -> {
                        val sha = msg.optString("sha256")
                        if (sha.isNotEmpty()) post { listener.onUpdate(sha) }
                    }
                    "goto" -> {
                        val id = if (msg.isNull("page")) null else msg.optString("page").ifEmpty { null }
                        val back = msg.optBoolean("back", false)
                        post { listener.onGoto(id, back) }
                    }
                    "wifiok" -> guard.delivered(msg.optInt("c"))
                    "denied" -> { denied = true; break }
                } } catch (e: java.io.IOException) { throw e } catch (_: Exception) { }
            }
            pinger.interrupt()
        } catch (_: SecureLink.WrongComputer) {
            wrong[addr] = SystemClock.elapsedRealtime() + 30_000
            sawWrong = true
        } catch (_: Exception) {
        } finally {
            pairing = null
            out = null
            socket = null
            try { s.close() } catch (_: Exception) {}
        }
        return denied || refused
    }

    private fun closeQuietly() {
        try { socket?.close() } catch (_: Exception) {}
    }

    private fun sleep(ms: Long) {
        try { Thread.sleep(ms) } catch (_: InterruptedException) {}
    }
}
