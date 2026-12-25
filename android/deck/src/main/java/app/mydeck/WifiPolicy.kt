package app.mydeck

/**
 * Wi-Fi'yi ne zaman kapatıp açacağımıza karar verir.
 * Modem yanıt veriyorsa sorun Wi-Fi'de değildir (bilgisayar kapalıdır), hiçbir şey yapılmaz.
 * Süreler milisaniye; saat olarak tabletin açılışından beri geçen süre kullanılır.
 */
class WifiPolicy {
    companion object {
        private const val MIN = 60_000L
        /** İlk onarım 3 dakika sonra; işe yaramazsa aralık uzar, en fazla saatte bir denenir. */
        val WAITS = longArrayOf(3 * MIN, 10 * MIN, 30 * MIN, 60 * MIN)
    }

    var downSince = -1L; private set
    var repairs = 0; private set
    private var lastRepair = -1L

    /** @param known bu modem daha önce yanıt vermiş mi; hiç vermediyse sessizliği bir şey anlatmaz */
    fun shouldRepair(now: Long, wifiOn: Boolean, known: Boolean, gatewayOk: Boolean): Boolean {
        if (!wifiOn || !known || gatewayOk) { reset(); return false }
        if (downSince < 0) downSince = now
        val from = maxOf(downSince, lastRepair)
        return now - from >= WAITS[repairs.coerceAtMost(WAITS.size - 1)]
    }

    fun repaired(now: Long) { repairs++; lastRepair = now }

    fun reset() { downSince = -1L; lastRepair = -1L; repairs = 0 }
}
