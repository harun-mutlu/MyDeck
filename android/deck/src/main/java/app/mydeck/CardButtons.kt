package app.mydeck

import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.Path
import android.graphics.PorterDuff
import android.graphics.PorterDuffColorFilter
import android.graphics.RectF
import android.graphics.Typeface
import android.os.SystemClock
import kotlin.math.max
import kotlin.math.min

/** Bilgi kartının içindeki düğme. plain: simge kartın yazı renginde çizilir. */
class CardButton(val label: String, val icon: Bitmap?, val plain: Boolean, val ask: Boolean, val nav: String?, val target: String?)

/** Satırlarına dokunulan kart: satır düğmesinin simgesi ve önce sorup sormayacağı. */
class RowTouch(val icon: Bitmap?, val ask: Boolean)

enum class ButtonShape { FULL, TEXT, ICON, TALL }

class ButtonSpot(val area: RectF, val shape: ButtonShape)

// Düğmelerin karttaki yeri. Bilgisayardaki karşılığı CardButtons.cs; biri değişirse öbürü de değişmeli.
object CardButtons {
    const val TOUCH = 44f
    private const val GAP = 8f
    private const val EDGE = 12f
    private const val NARROW = 52f
    private const val BROAD = 80f

    private fun side(h: Float) = h < 200
    private fun pad(w: Float) = if (w < 200) 12f else 14f
    private fun stack(h: Float) = if ((h - 2 * EDGE - GAP) / 2 >= 40) 2 else 1

    fun fits(all: Int, w: Float, h: Float): Int {
        val count = min(all, 4)
        if (count <= 0) return 0
        if (side(h)) return if (w < 230 || h < TOUCH + 2 * EDGE) 0 else min(count, (if (w < 430) 1 else 2) * stack(h))
        return min(count, max(0, ((w - 2 * pad(w) + GAP) / (TOUCH + GAP)).toInt()))
    }

    /** Düğmelerin sağdan ve alttan kapladığı yer. */
    fun inset(count: Int, w: Float, h: Float): Pair<Float, Float> {
        val n = fits(count, w, h)
        if (n == 0) return 0f to 0f
        if (!side(h)) return 0f to TOUCH + pad(w)
        if (n == 1) return EDGE + BROAD to 0f
        val cols = (n + stack(h) - 1) / stack(h)
        return EDGE + cols * NARROW + (cols - 1) * GAP to 0f
    }

    fun place(wide: List<Float>, w: Float, h: Float): List<ButtonSpot> {
        val n = fits(wide.size, w, h)
        val made = ArrayList<ButtonSpot>()
        if (n == 0) return made
        if (side(h)) {
            if (n == 1) { made.add(ButtonSpot(RectF(w - EDGE - BROAD, EDGE, w - EDGE, h - EDGE), ButtonShape.TALL)); return made }
            val rows = stack(h)
            val left = w - inset(n, w, h).first
            val tall = (h - 2 * EDGE - (rows - 1) * GAP) / rows
            for (i in 0 until n) {
                val x = left + i / rows * (NARROW + GAP)
                val y = EDGE + i % rows * (tall + GAP)
                made.add(ButtonSpot(RectF(x, y, x + NARROW, y + tall), ButtonShape.ICON))
            }
            return made
        }
        val p = pad(w)
        val room = w - 2 * p - GAP * (n - 1)
        val text = wide.take(n).sum()
        val shape = if (text + 46 * n <= room) ButtonShape.FULL else if (text + 22 * n <= room) ButtonShape.TEXT else ButtonShape.ICON
        val more = when (shape) { ButtonShape.FULL -> 46f; ButtonShape.TEXT -> 22f; else -> 0f }
        var x = p
        for (i in 0 until n) {
            val e = if (more > 0) wide[i] + more + (room - text - more * n) / n else room / n
            made.add(ButtonSpot(RectF(x, h - p - TOUCH, x + e, h - p), shape))
            x += e + GAP
        }
        return made
    }

    fun rowsFit(w: Float, h: Float) = w >= 230 || h >= 170
}

/** Kartın içinde basılan yer. Alan kartın sol üst köşesine göre, ekran pikseliyle. */
class CardZone(val key: String, val area: RectF, val button: Int, val row: String?, val ask: Boolean)

// Basılan düğmelerin o anki hali: soruyor, yapılıyor, oldu, olmadı. Bilgisayardaki karşılığı CardTouch.cs içinde.
object CardRuns {
    private class Run(val state: String, val at: Long, var until: Long, var waits: Boolean)

    private val now = HashMap<String, Run>()
    private val orders = HashMap<String, List<String>>()
    private val zones = HashMap<String, ArrayList<CardZone>>()
    var pressed: String? = null

    fun button(tile: String, i: Int) = "$tile#$i"
    fun row(tile: String, key: String) = "$tile/$key"

    fun state(key: String): String? {
        val r = now[key] ?: return null
        if (r.until >= SystemClock.uptimeMillis()) return r.state
        now.remove(key)
        return null
    }

    private fun put(key: String, state: String, ms: Long, waits: Boolean = false) {
        val t = SystemClock.uptimeMillis()
        now[key] = Run(state, t, t + ms, waits)
    }

    /** Dokunuşu işler; iş şimdi çalışacaksa doğru döner. */
    fun tap(key: String, ask: Boolean): Boolean {
        val s = state(key)
        if (s != null && s != "ask") return false
        if (ask && s == null) { put(key, "ask", 3000); return false }
        put(key, "run", 40_000)
        return true
    }

    /** strike: bitmiş satır, eklentinin yeni bilgisi gelene kadar üstü çizili bekler. */
    fun done(key: String, ok: Boolean, strike: Boolean) {
        if (state(key) != "run") return
        put(key, if (ok) "ok" else "bad", if (!ok) 2600 else if (strike) 6000 else 1300, ok && strike)
    }

    /** Bağlantı koptu: sonucu bilinmeyen işler dönüp durmasın. */
    fun drop() { for (k in now.filterValues { it.state == "run" }.keys.toList()) put(k, "bad", 2600) }

    fun fresh(tile: String) {
        for ((k, r) in now) if (r.waits && k.startsWith("$tile/")) { r.until = max(r.at + 1300, SystemClock.uptimeMillis()); r.waits = false }
    }

    private fun rowsOf(tile: String) = now.keys.filter { it.startsWith("$tile/") && state(it) != null }

    /** Satırların hali değişince kartın hazır resmi yenilensin diye. */
    fun stamp(tile: String): String = if (now.isEmpty()) "" else rowsOf(tile).sorted().joinToString("\n") { "$it ${state(it)}" }

    /** Bir satır çalışırken durumu değişse de yeri değişmesin. */
    fun keep(tile: String, list: List<RichItem>): List<RichItem> {
        val was = orders[tile]
        if (was == null || rowsOf(tile).isEmpty()) { orders[tile] = list.map { it.key }; return list }
        return list.sortedBy { i -> was.indexOf(i.key).let { if (it < 0) Int.MAX_VALUE else it } }
    }

    /** Kart yeniden ne zaman çizilsin; 0 ise gerek yok. */
    fun wait(tile: String): Long {
        if (now.isEmpty()) return 0
        val t = SystemClock.uptimeMillis()
        var least = 0L
        for ((k, r) in now) {
            if (r.until < t || !(k.startsWith("$tile/") || k.startsWith("$tile#"))) continue
            val ms = if (r.state == "run") 33L else r.until - t + 1
            if (least == 0L || ms < least) least = ms
        }
        return least
    }

    fun clearZones(tile: String) { zones[tile]?.clear() }
    fun addZone(tile: String, z: CardZone) { zones.getOrPut(tile) { ArrayList() }.add(z) }
    fun zoneAt(tile: String, x: Float, y: Float): CardZone? = zones[tile]?.lastOrNull { it.area.contains(x, y) }
}

// Kart içindeki düğmelerin boyası; ölçüler dp, tuval baştan ölçeklenir. Bilgisayardaki karşılığı ButtonPaint, CardTouch.cs içinde.
class ButtonPaint {
    private val fill = Paint(Paint.ANTI_ALIAS_FLAG)
    private val stroke = Paint(Paint.ANTI_ALIAS_FLAG).apply { style = Paint.Style.STROKE; strokeCap = Paint.Cap.ROUND; strokeJoin = Paint.Join.ROUND }
    private val text = Paint(Paint.ANTI_ALIAS_FLAG or Paint.SUBPIXEL_TEXT_FLAG)
    private val image = Paint(Paint.FILTER_BITMAP_FLAG or Paint.ANTI_ALIAS_FLAG)
    private val box = RectF()
    private val path = Path()
    private val filters = HashMap<Int, PorterDuffColorFilter>()

    private var back = 0
    private var line = 0
    private var ink = 0
    private var soft = 0
    private var vivid = 0
    private var good = 0
    private var bad = 0
    private var radius = 12f

    fun dress(th: Theme, tint: Int?, picture: Boolean, density: Float) {
        radius = if (th.radius / density < 8) 6f else 12f
        if (picture) {
            back = Color.argb(158, 10, 12, 16); line = Color.argb(71, 255, 255, 255); ink = Color.WHITE; soft = Color.rgb(0xD5, 0xD9, 0xE0); vivid = Color.WHITE
            good = Color.rgb(0x4A, 0xDE, 0x80); bad = Color.rgb(0xFF, 0x8A, 0x9B)
            return
        }
        val light = CardPainter.isLight(th)
        ink = th.text
        soft = CardPainter.mix(th.sub, ink, 0.4f)
        back = CardPainter.withAlpha(CardPainter.mix(th.tile, ink, if (light) 0.07f else 0.13f), 0.92f)
        line = CardPainter.withAlpha(ink, if (light) 0.22f else 0.2f)
        vivid = tint ?: th.accent
        good = RichCard.stateColor("good", th)
        bad = RichCard.stateColor("bad", th).let { if (light) it else CardPainter.mix(it, Color.WHITE, 0.35f) }
    }

    private fun say(state: String) = I18n.t(when (state) { "ask" -> "Are you sure?"; "run" -> "Working"; "ok" -> "It worked"; else -> "Didn't work" })

    fun wide(s: String, size: Float): Float { text.typeface = FACE; text.textSize = size; return text.measureText(s) }

    private fun put(s: String, x: Float, cy: Float, size: Float, col: Int) {
        text.typeface = FACE; text.textSize = size; text.color = col
        text.textAlign = Paint.Align.LEFT
        canvas!!.drawText(s, x, cy + size * 0.35f, text)
    }

    private fun cut(s: String, size: Float, most: Float): String {
        if (wide(s, size) <= most) return s
        var t = s
        while (t.length > 1 && text.measureText("$t…") > most) t = t.dropLast(1).trimEnd()
        return "$t…"
    }

    /** Adı en çok üç satıra böler; sığmayan kelime ortasından ayrılır. */
    private fun wrap(s: String, size: Float, most: Float): List<String> {
        val lines = ArrayList<String>()
        var now = ""
        for (word in s.split(' ')) {
            var w = word
            if (w.isEmpty()) continue
            if (now.isNotEmpty() && wide("$now $w", size) <= most) { now += " $w"; continue }
            if (now.isNotEmpty()) { lines.add(now); now = "" }
            while (w.length > 1 && wide(w, size) > most) {
                var n = w.length - 1
                while (n > 1 && wide(w.substring(0, n), size) > most) n--
                lines.add(w.substring(0, n))
                w = w.substring(n)
            }
            now = w
        }
        if (now.isNotEmpty()) lines.add(now)
        if (lines.size <= 3) return lines
        return listOf(lines[0], lines[1], cut(lines[2] + " " + lines[3], size, most))
    }

    private var canvas: Canvas? = null

    /** row: satır sonundaki düğme; çalışmıyorken yalnız simge. */
    fun button(c: Canvas, area: RectF, name: String, icon: Bitmap?, plain: Boolean, shape: ButtonShape, state: String?, pressed: Boolean, row: Boolean = false) {
        canvas = c
        var words = if (state == null) name else say(state)
        val q = RectF(area)
        val tight = row || shape == ButtonShape.ICON || (state != null && shape != ButtonShape.TALL && wide(words, 14f) + 46 > q.width())
        if (pressed) q.inset(q.width() * 0.025f, q.height() * 0.025f)
        val asking = state == "ask"
        val col = when (state) { "ask" -> WARM_INK; "ok" -> good; "bad" -> bad; "run" -> soft; else -> ink }
        if (!row || state != null) {
            box.set(q.left + 0.5f, q.top + 0.5f, q.right - 0.5f, q.bottom - 0.5f)
            fill.color = if (asking) WARM else back
            c.drawRoundRect(box, radius, radius, fill)
            stroke.strokeWidth = 1f
            stroke.color = if (asking) WARM else if (state == "ok" || state == "bad") col else if (pressed) vivid else line
            c.drawRoundRect(box, radius, radius, stroke)
        }
        val cx = q.centerX()
        val cy = q.centerY()
        fun sign(x: Float, y: Float, size: Float) { if (state == null) icon(icon, plain, x, y, size, col) else mark(state, x, y, size, col) }
        if (shape == ButtonShape.TALL) {
            val lines = wrap(words, 12f, q.width() - 12)
            val top = cy - (28 + lines.size * 15) / 2f
            sign(cx, top + 10.5f, 21f)
            for (i in lines.indices) put(lines[i], cx - wide(lines[i], 12f) / 2, top + 28 + 15 * i + 7.5f, 12f, col)
            return
        }
        if (tight) {
            if (!asking) { sign(cx, cy, 18f); return }
            val ask = if (row) say("ask") else I18n.t("Sure?")
            var z = 12f
            while (z > 9 && wide(ask, z) > q.width() - 4) z -= 0.5f
            put(ask, cx - wide(ask, z) / 2, cy, z, col)
            return
        }
        val lead = if (state != null || shape == ButtonShape.FULL) 26 else 0
        words = cut(words, 14f, q.width() - 12 - lead)
        val left = cx - (lead + wide(words, 14f)) / 2
        if (lead > 0) sign(left + 9, cy, 18f)
        put(words, left + lead, cy, 14f, col)
    }

    /** Listede satırın başındaki yuvarlak işaret kutusu. */
    fun check(c: Canvas, x: Float, y: Float, state: String?, pressed: Boolean) {
        canvas = c
        if (state == "run") { mark("run", x, y, 18f, soft); return }
        fill.color = if (state == "ok") good else back
        c.drawCircle(x, y, 11f, fill)
        stroke.strokeWidth = 2f
        stroke.color = when (state) { "ok" -> good; "bad" -> bad; else -> if (pressed) vivid else soft }
        c.drawCircle(x, y, 11f, stroke)
        if (state == "ok" || state == "bad") mark(state, x, y, 13f, if (state == "ok") DARK else bad)
    }

    private fun icon(b: Bitmap?, plain: Boolean, x: Float, y: Float, size: Float, col: Int) {
        if (b == null) return
        image.colorFilter = if (plain) filters.getOrPut(col) { PorterDuffColorFilter(col, PorterDuff.Mode.SRC_IN) } else null
        box.set(x - size / 2, y - size / 2, x + size / 2, y + size / 2)
        canvas!!.drawBitmap(b, null, box, image)
    }

    private fun mark(state: String, x: Float, y: Float, size: Float, col: Int) {
        val c = canvas!!
        val q = size * 0.36f
        stroke.color = col
        stroke.strokeWidth = size * 0.13f
        when (state) {
            "ok" -> {
                path.reset(); path.moveTo(x - q, y + q * 0.1f); path.lineTo(x - q * 0.25f, y + q * 0.8f); path.lineTo(x + q, y - q * 0.7f)
                c.drawPath(path, stroke)
            }
            "bad" -> {
                c.drawLine(x - q * 0.8f, y - q * 0.8f, x + q * 0.8f, y + q * 0.8f, stroke)
                c.drawLine(x + q * 0.8f, y - q * 0.8f, x - q * 0.8f, y + q * 0.8f, stroke)
            }
            "ask" -> {
                stroke.strokeWidth = size * 0.09f
                c.drawCircle(x, y, size * 0.45f, stroke)
                put("?", x - wide("?", size * 0.72f) / 2, y, size * 0.72f, col)
            }
            else -> {
                val r = size / 2 - 1.5f
                stroke.strokeWidth = 2.5f
                stroke.color = line
                c.drawCircle(x, y, r, stroke)
                stroke.color = vivid
                box.set(x - r, y - r, x + r, y + r)
                c.drawArc(box, SystemClock.uptimeMillis() % 800 * 0.45f - 90, 90f, false, stroke)
            }
        }
    }

    private companion object {
        val FACE: Typeface = Typeface.create("sans-serif-medium", Typeface.NORMAL)
        val WARM = Color.rgb(0xFF, 0xC3, 0x6B)
        val WARM_INK = Color.rgb(0x24, 0x17, 0x03)
        val DARK = Color.rgb(0x0A, 0x0B, 0x0E)
    }
}
