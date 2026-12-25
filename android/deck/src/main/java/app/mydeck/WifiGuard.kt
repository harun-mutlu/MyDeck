package app.mydeck

import android.content.Context
import android.net.wifi.WifiManager
import android.os.Build
import android.os.SystemClock
import org.json.JSONArray
import org.json.JSONObject
import java.net.InetSocketAddress
import java.net.Socket

/**
 * Takılan Wi-Fi'yi kapatıp açar ve olanları not eder; notlar bağlantı gelince bilgisayara gönderilir.
 * Android 10 ve sonrası uygulamaların Wi-Fi'yi açıp kapatmasına izin vermez, orada yalnızca not tutulur.
 */
class WifiGuard(context: Context) {
    private val wifi = context.applicationContext.getSystemService(Context.WIFI_SERVICE) as WifiManager
    private val prefs = context.getSharedPreferences("mydeck-wifi", Context.MODE_PRIVATE)
    private val policy = WifiPolicy()

    private var lastProbe = 0L
    private var searchSince = 0L
    private var okCount = 0
    private var badCount = 0
    private var repairCount = 0

    /** Uygulama tam Wi-Fi kapalıyken kapandıysa Wi-Fi'yi geri açar. */
    fun recover() {
        if (!prefs.getBoolean("off", false)) return
        try { turnOn() } catch (_: Exception) {}
    }

    /** Bilgisayar bulunamadığında çağrılır; gerekirse onarır. */
    fun searching(alive: () -> Boolean) {
        try {
            val now = SystemClock.elapsedRealtime()
            if (searchSince == 0L) searchSince = now
            if (lastProbe != 0L && now - lastProbe < 30_000) return
            lastProbe = now
            recover()
            val on = wifi.isWifiEnabled
            val ok = on && gatewayOk()
            if (ok) okCount++ else badCount++
            if (policy.shouldRepair(SystemClock.elapsedRealtime(), on, known(), ok) &&
                Build.VERSION.SDK_INT < 29 && alive()) repair(alive)
        } catch (_: Exception) {}
    }

    /** Bilgisayara bağlanınca: arama uzun sürdüyse özetini ekler, bekleyen notları döndürür. */
    fun connected(): JSONObject? {
        val took = if (searchSince == 0L) 0L else SystemClock.elapsedRealtime() - searchSince
        if (took >= 60_000) note(JSONObject().put("k", "search").put("sec", took / 1000)
            .put("ok", okCount).put("bad", badCount).put("fix", repairCount))
        searchSince = 0L; lastProbe = 0L; okCount = 0; badCount = 0; repairCount = 0
        policy.reset()
        Thread({ try { gatewayOk() } catch (_: Exception) {} }, "mydeck-modem").apply { isDaemon = true; start() }
        val list = notes()
        return if (list.length() == 0) null
            else JSONObject().put("t", "wifilog").put("now", System.currentTimeMillis()).put("e", list)
    }

    /** Bilgisayar ilk [count] notu kaydettiğini bildirdi. */
    fun delivered(count: Int) {
        val old = notes()
        val rest = JSONArray()
        for (i in count.coerceAtLeast(0) until old.length()) rest.put(old.get(i))
        prefs.edit().putString("notes", rest.toString()).apply()
    }

    private fun repair(alive: () -> Boolean) {
        val before = wifi.connectionInfo
        val down = (SystemClock.elapsedRealtime() - policy.downSince) / 1000
        prefs.edit().putBoolean("off", true).commit()
        val accepted = try {
            @Suppress("DEPRECATION")
            val done = wifi.setWifiEnabled(false)
            if (done) {
                waitFor(10_000, alive) { wifi.wifiState == WifiManager.WIFI_STATE_DISABLED }
                waitFor(3_000, alive) { false }
            }
            done
        } finally { turnOn() }
        val fixed = accepted && waitFor(45_000, alive) { gatewayOk() }
        policy.repaired(SystemClock.elapsedRealtime())
        repairCount++
        note(JSONObject().put("k", "repair").put("ok", fixed).put("sec", down)
            .put("link", before?.supplicantState?.name ?: "?").put("rssi", before?.rssi ?: 0))
    }

    private fun turnOn() {
        @Suppress("DEPRECATION")
        for (i in 0 until 5) {
            if (wifi.setWifiEnabled(true)) { prefs.edit().putBoolean("off", false).commit(); return }
            pause(1000)
        }
    }

    private fun waitFor(ms: Long, alive: () -> Boolean, done: () -> Boolean): Boolean {
        val until = SystemClock.elapsedRealtime() + ms
        while (alive() && SystemClock.elapsedRealtime() < until) {
            if (done()) return true
            pause(500)
        }
        return false
    }

    private fun gateway(): String? {
        val g = wifi.dhcpInfo?.gateway ?: 0
        if (g == 0) return null
        return "${g and 0xFF}.${g shr 8 and 0xFF}.${g shr 16 and 0xFF}.${g shr 24 and 0xFF}"
    }

    private fun known(): Boolean {
        val seen = prefs.getString("gateway", null) ?: return false
        return gateway().let { it == null || it == seen }
    }

    private fun gatewayOk(): Boolean {
        val gw = gateway() ?: return false
        val ok = ping(gw) || intArrayOf(80, 53, 443).any { answers(gw, it) }
        if (ok && prefs.getString("gateway", null) != gw) prefs.edit().putString("gateway", gw).apply()
        return ok
    }

    private fun ping(host: String): Boolean {
        var p: Process? = null
        return try {
            p = ProcessBuilder("/system/bin/ping", "-c", "1", "-w", "3", host).redirectErrorStream(true).start()
            p.waitFor() == 0
        } catch (_: Exception) { false } finally { p?.destroy() }
    }

    /** Bağlantıyı reddetmesi de modemin ayakta olduğunu gösterir. */
    private fun answers(host: String, port: Int): Boolean = try {
        Socket().use { it.connect(InetSocketAddress(host, port), 700) }
        true
    } catch (e: Exception) { e.toString().contains("ECONNREFUSED") }

    private fun notes(): JSONArray =
        try { JSONArray(prefs.getString("notes", "[]")) } catch (_: Exception) { JSONArray() }

    private fun note(entry: JSONObject) {
        val old = notes()
        val list = JSONArray()
        for (i in (old.length() - 39).coerceAtLeast(0) until old.length()) list.put(old.get(i))
        list.put(entry.put("at", System.currentTimeMillis()))
        prefs.edit().putString("notes", list.toString()).commit()
    }

    private fun pause(ms: Long) {
        try { Thread.sleep(ms) } catch (_: InterruptedException) {}
    }
}
