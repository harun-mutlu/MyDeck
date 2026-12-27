package app.mydeck

import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.ColorMatrixColorFilter
import android.graphics.LinearGradient
import android.graphics.Paint
import android.graphics.Path
import android.graphics.PorterDuff
import android.graphics.PorterDuffColorFilter
import android.graphics.PorterDuffXfermode
import android.graphics.RectF
import android.graphics.Shader
import android.graphics.Typeface
import java.text.DecimalFormat
import java.text.DecimalFormatSymbols
import java.util.Locale
import kotlin.math.abs
import kotlin.math.max
import kotlin.math.min
import kotlin.math.roundToInt

class RichItem(val name: String, val value: String?, val state: String?, val pct: Float?, val key: String = name)

class RichData(
    val layout: String, val state: String?, val status: String?, val items: List<RichItem>,
    val numberName: String?, val unit: String?, val empty: String?, val note: String?,
    val points: List<Double?>?, val span: String?, val image: Bitmap?,
    // Kartın grafik ayarları: line, bars ya da boş (içi dolu); ortalama çizgisinin değeri; en yüksek yazılsın mı
    val style: String? = null, val mean: Double? = null, val peak: Boolean? = null,
) {
    fun view(wanted: String?): String {
        val known = when (layout) {
            "values" -> listOf("values", "rings", "list")
            "graph" -> listOf("graph", "number")
            "image" -> listOf("cover", "whole")
            "status" -> listOf("status", "list")
            else -> listOf(layout)
        }
        return if (wanted in known) wanted!! else known[0]
    }
}

// Eklentilerin zengin kartları: özet, birkaç değer, halkalar, liste, geçmiş grafiği, resim, durum ışığı.
// Bilgisayardaki karşılığı RichCard.cs; biri değişirse öbürü de değişmeli.
class RichCard(private val d: Float) {
    private class Cached(val data: Any, val view: String, val title: String, val own: Int?, val th: Theme, val lang: String, val bmp: Bitmap, val stamp: String, val marks: List<Mark>)

    /** Dokunulan satırın düğmesi; dönen işaret aksın diye hazır resmin üstüne her karede çizilir. */
    private class Mark(val key: String, val row: String, val check: Boolean, val spot: RectF, val zone: RectF)

    // Kartın içi yalnız bilgi değişince çizilir; sayfadaki başka kartlar hareket ederken hazır resmi basılır.
    private val cache = HashMap<String, Cached>()

    private val soft = Paint(Paint.FILTER_BITMAP_FLAG)

    fun clear() = cache.clear()

    fun draw(c: Canvas, id: String, data: RichData, view: String, title: String, own: Int?, r: RectF, th: Theme, inner: RectF, rows: RowTouch?, tint: Int?, real: RectF, old: Mood? = null) {
        stamped(c, id, data, view, title, own, r, th, inner, if (rows == null) null else id, old) { it.draw(data, view) }
        if (rows == null || cache[id] == null) return
        keys.dress(th, tint ?: th.accent, false, d)
        c.save()
        c.translate(r.left + 1, r.top + 1); c.scale(d, d)
        for (m in cache[id]!!.marks) {
            val state = CardRuns.state(m.key)
            val pressed = CardRuns.pressed == m.key
            if (m.check) keys.check(c, m.spot.centerX(), m.spot.centerY(), state, pressed)
            else keys.button(c, m.spot, "", rows.icon, true, ButtonShape.ICON, state, pressed, row = true)
            val q = RectF(r.left + 1 + m.zone.left * d, r.top + 1 + m.zone.top * d, r.left + 1 + m.zone.right * d, r.top + 1 + m.zone.bottom * d)
            CardLook.now?.toReal(q)
            q.offset(-real.left, -real.top)
            CardRuns.addZone(id, CardZone(m.key, q, -1, m.row, !m.check && rows.ask))
        }
        c.restore()
    }

    /** Kartın içini hazır resimden basar; bilgisi ya da görünümü değiştiyse önce yeniden çizer. */
    private fun stamped(c: Canvas, id: String, data: Any, view: String, title: String, own: Int?, r: RectF, th: Theme, inner: RectF, tile: String?, old: Mood?, paint: (Painter) -> Unit) {
        // Yazısı büyütülen kartta hazır resim büyümüş haliyle tutulur, yoksa bulanık görünür
        val s = CardLook.s
        val w = ((r.width() - 2) * s).roundToInt()
        val h = ((r.height() - 2) * s).roundToInt()
        if (w < 20 || h < 20) return
        val was = cache[id]
        val stamp = if (tile == null) "" else CardRuns.stamp(id)
        val hit = was != null && was.data === data && was.view == view && was.title == title && was.own == own && was.th === th &&
            was.lang == I18n.lang && was.bmp.width == w && was.bmp.height == h &&
            was.stamp == stamp
        val bmp = if (hit) was!!.bmp else {
            val same = was != null && was.bmp.width == w && was.bmp.height == h
            val b = if (same) was!!.bmp.also { it.eraseColor(0) } else Bitmap.createBitmap(w, h, Bitmap.Config.ARGB_8888)
            val art = Painter(Canvas(b), (inner.width() - 2) / d, (inner.height() - 2) / d, w / d / s, h / d / s, th, own, title, d * s, tile, old)
            paint(art)
            cache[id] = Cached(data, view, title, own, th, I18n.lang, b, stamp, art.marks)
            b
        }
        if (s == 1f) c.drawBitmap(bmp, r.left + 1, r.top + 1, null)
        else {
            c.save()
            c.translate(r.left + 1, r.top + 1); c.scale(1 / s, 1 / s)
            c.drawBitmap(bmp, 0f, 0f, soft)
            c.restore()
        }
    }

    /** Bilgisi olmayan kartın içi: beklerken soluk kalıp, olmayınca sebebi. */
    fun drawMood(c: Canvas, id: String, m: Mood, title: String, r: RectF, th: Theme, inner: RectF) =
        stamped(c, id, m, m.kind, title, null, r, th, inner, null, null) { it.mood(m) }

    /** Düz sayı kartının sağ üstündeki yaş rozeti; kapladığı eni piksel olarak döndürür. */
    fun drawAge(c: Canvas, m: Mood, r: RectF, th: Theme): Float {
        c.save()
        c.translate(r.left, r.top); c.scale(d, d)
        val e = Painter(c, r.width() / d, r.height() / d, r.width() / d, r.height() / d, th, null, "", 1f, null, null).age(m)
        c.restore()
        return e * d
    }

    private val keys = ButtonPaint()

    companion object {
        private fun light(th: Theme) = (0.299f * Color.red(th.tile) + 0.587f * Color.green(th.tile) + 0.114f * Color.blue(th.tile)) / 255f > 0.55f

        fun stateColor(state: String?, th: Theme): Int {
            val l = light(th)
            return Color.parseColor(when (state) {
                "good" -> if (l) "#2F7D4A" else "#4ADE80"
                "warn" -> if (l) "#9A6200" else "#FFC36B"
                "bad" -> if (l) "#C02A40" else "#FF5C74"
                else -> if (l) "#7A6E60" else "#8A93A3"
            })
        }

        /** Eskimiş bilginin rengi: canlılığı gider, zemine biraz yaklaşır. */
        fun faded(c: Int, th: Theme): Int {
            val l = (0.299f * Color.red(c) + 0.587f * Color.green(c) + 0.114f * Color.blue(c)).toInt()
            return CardPainter.mix(CardPainter.mix(c, Color.rgb(l, l, l), 0.88f), th.tile, 0.16f)
        }

        // Eskimiş resim: rengin %12'si kalır, %28 kararır. Bilgisayarda da aynı sayılar.
        private val GRAY = ColorMatrixColorFilter(floatArrayOf(
            0.276f, 0.372f, 0.072f, 0f, 0f, 0.189f, 0.459f, 0.072f, 0f, 0f, 0.189f, 0.372f, 0.159f, 0f, 0f, 0f, 0f, 0f, 1f, 0f))

        private fun rank(s: String?) = when (s) { "bad" -> 0; "warn" -> 1; "good" -> 3; else -> 2 }

        /** Kartın çerçevesine vurulacak renk; olağan durumda yok. */
        fun tint(data: RichData, th: Theme, own: Int?): Int? {
            if (own != null) return own
            val s = if (data.layout == "status") data.items.minByOrNull { rank(it.state) }?.state else data.state
            return if (s == "bad" || s == "warn") stateColor(s, th) else null
        }

        fun format(n: Double): String {
            val s = DecimalFormatSymbols(if (I18n.lang == "tr") Locale("tr", "TR") else Locale.US)
            return DecimalFormat(if (abs(n) >= 100) "0" else "0.#", s).apply { roundingMode = java.math.RoundingMode.HALF_UP }.format(n)
        }
    }

    // Ölçüler dp cinsinden; tuval baştan ölçeklenir.
    private inner class Painter(private val c: Canvas, private val w: Float, private val h: Float,
        // Kartın tamamı; düğme varsa içerik bundan küçüktür
        private val fw: Float, private val fh: Float,
        private val th: Theme, own: Int?, private val title: String, private val zoom: Float, private val tile: String?,
        // Doluysa bilgi eskimiştir: renkler solar, sağ üstte yaşı yazar
        private val old: Mood?) {
        val marks = ArrayList<Mark>()
        private val p = if (w < 200) 14f else 18f
        private val ink = worn(th.text)
        private val sub = worn(th.sub)
        // Duvar kâğıdının üstünde okunsun diye küçük yazılar temanın soluk renginden biraz daha açık
        private val soft = worn(mix(th.sub, th.text, 0.4f))
        private val acc = worn(own ?: th.accent)
        private val isLight = light(th)
        private val radius = th.radius / d
        private val fill = Paint(Paint.ANTI_ALIAS_FLAG)
        private val stroke = Paint(Paint.ANTI_ALIAS_FLAG).apply { style = Paint.Style.STROKE; strokeCap = Paint.Cap.ROUND; strokeJoin = Paint.Join.ROUND }
        private val text = Paint(Paint.ANTI_ALIAS_FLAG or Paint.SUBPIXEL_TEXT_FLAG)
        private val box = RectF()
        private val upper: Locale = if (I18n.lang == "tr") Locale("tr", "TR") else Locale.US

        private fun worn(col: Int) = if (old == null) col else faded(col, th)
        private fun stateColor(state: String?, th: Theme) = worn(RichCard.stateColor(state, th))

        fun mood(m: Mood) {
            c.scale(zoom, zoom)
            if (m.kind == "wait") waiting(m.shape) else failed(m)
        }

        fun draw(data: RichData, view: String) {
            c.scale(zoom, zoom)
            if (view !in listOf("cover", "whole", "graph", "summary") && data.items.isEmpty()) nothing(data)
            else when (view) {
                "summary" -> summary(data)
                "values" -> values(data.items)
                "rings" -> rings(data.items)
                "list" -> if (tile != null) touchList(data.items, tile) else list(data.items)
                "graph" -> graph(data)
                "cover", "whole" -> picture(data, view == "whole")
                "status" -> if (tile != null) touchStatus(data.items, tile) else status(data.items)
            }
            // Köşelerden taşan resim ve grafik dolgusu kartın yuvarlak kenarına uydurulur
            val out = Path().apply {
                box.set(0f, 0f, fw, fh)
                addRoundRect(box, radius, radius, Path.Direction.CW)
                fillType = Path.FillType.INVERSE_WINDING
            }
            fill.xfermode = PorterDuffXfermode(PorterDuff.Mode.CLEAR)
            c.drawPath(out, fill)
            fill.xfermode = null
        }

        // ---- yazı ----

        private fun face(weight: Int) = when (weight) { 700 -> BOLD; 600 -> MEDIUM; else -> REGULAR }

        private fun wide(s: String, size: Float, weight: Int = 400): Float {
            text.typeface = face(weight); text.textSize = size
            return text.measureText(s)
        }

        /** Yazıyı taban çizgisine koyar, sığmıyorsa kısaltır; kapladığı eni döndürür. */
        private fun put(str: String, x: Float, y: Float, size: Float, color: Int, weight: Int = 400, align: Int = LEFT, max: Float = w): Float {
            var s = str
            if (wide(s, size, weight) > max) {
                while (s.length > 1 && text.measureText("$s…") > max) s = s.dropLast(1).trimEnd()
                s += "…"
            }
            val e = text.measureText(s)
            text.color = color
            text.textAlign = Paint.Align.LEFT
            c.drawText(s, when (align) { CENTER -> x - e / 2; RIGHT -> x - e; else -> x }, y, text)
            return e
        }

        private fun fit(s: String, from: Float, weight: Int, max: Float, least: Float = 12f): Float {
            var size = from
            while (size > least && wide(s, size, weight) > max) size *= 0.94f
            return max(size, least)
        }

        // ---- parçalar ----

        private fun of(state: String?): Int? = if (state == "bad" || state == "warn") stateColor(state, th) else null
        private fun bright(col: Int) = if (isLight) col else mix(col, Color.WHITE, 0.35f)
        private fun mix(a: Int, b: Int, k: Float) = CardPainter.mix(a, b, k)
        private fun fade(col: Int, a: Float) = CardPainter.withAlpha(col, a)

        private fun pill(x: Float, y: Float, bw: Float, bh: Float, r: Float, col: Int) {
            fill.color = col
            box.set(x, y, x + bw, y + bh)
            c.drawRoundRect(box, r, r, fill)
        }

        private fun dot(x: Float, y: Float, r: Float, col: Int) { fill.color = col; c.drawCircle(x, y, r, fill) }

        // Renk tek başına kalmasın diye büyük ışıkların içinde işareti de var
        private fun light(x: Float, y: Float, r: Float, state: String?) {
            val col = stateColor(state, th)
            dot(x, y, r * 1.5f, fade(col, 0.18f))
            dot(x, y, r, col)
            if (r < 6) return
            stroke.color = if (isLight) Color.WHITE else Color.rgb(10, 11, 14)
            stroke.strokeWidth = max(1.6f, r * 0.2f)
            val q = r * 0.42f
            when (state) {
                "good" -> c.drawPath(Path().apply { moveTo(x - q, y + q * 0.1f); lineTo(x - q * 0.25f, y + q * 0.8f); lineTo(x + q * 1.05f, y - q * 0.7f) }, stroke)
                "bad" -> {
                    c.drawLine(x - q * 0.8f, y - q * 0.8f, x + q * 0.8f, y + q * 0.8f, stroke)
                    c.drawLine(x + q * 0.8f, y - q * 0.8f, x - q * 0.8f, y + q * 0.8f, stroke)
                }
                "warn" -> {
                    c.drawLine(x, y - q * 1.1f, x, y + q * 0.25f, stroke)
                    dot(x, y + q * 1.1f, stroke.strokeWidth / 2, stroke.color)
                }
                else -> c.drawLine(x - q * 0.8f, y, x + q * 0.8f, y, stroke)
            }
        }

        private fun bar(x: Float, y: Float, bw: Float, part: Float, col: Int) {
            pill(x, y, bw, 5f, 2.5f, fade(sub, 0.22f))
            if (part > 0) pill(x, y, max(5f, bw * part), 5f, 2.5f, col)
        }

        private fun badge(s: String, right: Float, y: Float, col: Int, max: Float): Float {
            val e = min(max, wide(s, 12f, 600) + 16)
            pill(right - e, y - 10, e, 20f, 10f, fade(mix(th.tile, col, if (isLight) 0.14f else 0.3f), 0.94f))
            put(s, right - e / 2, y + 4.3f, 12f, bright(col), 600, CENTER, e - 12)
            return e
        }

        private fun ring(x: Float, y: Float, size: Float, v: RichItem) {
            val l = max(4f, size * 0.095f)
            val r = size / 2 - l / 2
            stroke.strokeWidth = l
            stroke.color = fade(sub, 0.22f)
            c.drawCircle(x, y, r, stroke)
            val part = v.pct ?: 0f
            if (part > 0) {
                stroke.color = of(v.state) ?: acc
                box.set(x - r, y - r, x + r, y + r)
                c.drawArc(box, -90f, 360 * part, false, stroke)
            }
            val s = textOf(v)
            val z = fit(s, size * 0.29f, 600, size - l * 3)
            put(s, x, y + z * 0.35f, z, ink, 600, CENTER, size - l * 2)
        }

        private fun textOf(v: RichItem): String = v.value ?: v.pct?.let { val n = (it * 100).roundToInt(); if (I18n.lang == "tr") "%$n" else "$n%" } ?: ""

        private fun header(light: String? = null, right: String = "", rightColor: Int? = null) {
            if (old == null && CardLook.now?.noTitle == true) return
            var x = p
            if (light != null && old == null) { light(p + 5, p + 6, 5f, light); x += 18 }
            val e = if (old != null) age(old) + 8 else if (right.isNotEmpty()) put(right, w - p, p + 10, 12f, rightColor ?: soft, 600, RIGHT, (w - 2 * p) * 0.5f) + 10 else 0f
            text.letterSpacing = 0.06f
            put(title.uppercase(upper), x, p + 10, 11f, soft, 700, max = w - p - x - e)
            text.letterSpacing = 0f
        }

        /** "3 dk önce" rozeti; kapladığı eni döndürür. */
        fun age(m: Mood): Float {
            val warn = RichCard.stateColor("warn", th)
            val s = if (w < 230) m.ageShort else m.age
            val e = wide(s, 12f, 600) + 34
            val x = w - p - e
            val y = p + 5
            pill(x, y - 10, e, 20f, 10f, fade(mix(th.tile, warn, if (isLight) 0.14f else 0.28f), 0.96f))
            val col = bright(warn)
            val r = 5.2f
            stroke.color = col
            stroke.strokeWidth = 1.4f
            c.drawCircle(x + 14, y, r, stroke)
            c.drawPath(Path().apply { moveTo(x + 14, y - r * 0.55f); lineTo(x + 14, y + 0.3f); lineTo(x + 14 + r * 0.5f, y + r * 0.35f) }, stroke)
            put(s, x + 25, y + 4.3f, 12f, col, 600)
            return e
        }

        // ---- bilgi yokken ----

        // Gelecek bilginin biçiminde soluk kalıp. Bilerek hareketsiz: tableti boşuna yormasın.
        private fun waiting(shape: String?) {
            header(right = if (w >= 230) I18n.t("Waiting for information") else "")
            val ust = p + 26
            val bh = h - ust - p
            val bw = w - 2 * p
            val a = fade(soft, 0.36f)
            val b = fade(soft, 0.22f)
            fun lines(n: Int, bars: Boolean, lights: Boolean) {
                for (i in 0 until n) {
                    val y = ust + bh / n * (i + 0.5f)
                    var x = p
                    if (lights) { dot(p + 10, y, 9f, a); x += 32 }
                    pill(x, y - 5, (w - p - x) * when (i % 4) { 0 -> 0.42f; 1 -> 0.56f; 2 -> 0.36f; else -> 0.5f }, 10f, 5f, a)
                    if (w >= 230) pill(w - p - bw * 0.14f, y - 5, bw * 0.14f, 10f, 5f, b)
                    if (bars) pill(p, y + 11, bw, 4f, 2f, b)
                }
            }
            when {
                shape == "graph" -> {
                    pill(p, ust, bw * 0.3f, min(26f, bh * 0.3f), min(8f, bh * 0.15f), a)
                    stroke.color = a; stroke.strokeWidth = 2f
                    var x = p
                    while (x < w - p) { c.drawLine(x, h - p - bh * 0.2f, min(x + 6, w - p), h - p - bh * 0.2f, stroke); x += 13 }
                }
                shape == "image" -> {
                    val s = min(bh * 0.7f, 52f)
                    val cx = w / 2
                    val cy = ust + bh / 2
                    val e = s * 0.6f
                    stroke.color = a; stroke.strokeWidth = 2.4f
                    box.set(cx - e, cy - s / 2, cx + e, cy + s / 2)
                    c.drawRoundRect(box, 6f, 6f, stroke)
                    c.drawPath(Path().apply {
                        moveTo(cx - e * 0.7f, cy + s * 0.28f); lineTo(cx - e * 0.2f, cy - s * 0.08f); lineTo(cx + e * 0.15f, cy + s * 0.16f)
                        lineTo(cx + e * 0.4f, cy); lineTo(cx + e * 0.7f, cy + s * 0.28f)
                    }, stroke)
                    dot(cx + e * 0.45f, cy - s * 0.22f, s * 0.07f, a)
                }
                shape == "summary" && w >= 230 && h >= 200 -> {
                    val size = min(74f, min(bw / 3 - 14, bh * 0.5f))
                    for (i in 0 until 3) {
                        val x = p + bw / 3 * (i + 0.5f)
                        stroke.color = a; stroke.strokeWidth = 7f
                        c.drawCircle(x, ust + size / 2, size / 2 - 4, stroke)
                        pill(x - 20, ust + size + 10, 40f, 8f, 4f, b)
                    }
                    if (bh - size > 60) { pill(p, ust + size + 38, bw * 0.6f, 9f, 4.5f, a); pill(p, ust + size + 56, bw * 0.4f, 9f, 4.5f, b) }
                }
                shape == "summary" || shape == "values" || shape == "list" || shape == "status" ->
                    lines((bh / (if (shape == "values") 28 else 24)).toInt().coerceIn(1, if (shape == "summary") 3 else 4), shape == "values" && bh >= 110, shape == "status")
                else -> {
                    val t = (bh * 0.32f).coerceIn(10f, 34f)
                    pill(p, ust + bh / 2 - t, bw * 0.46f, t, min(8f, t / 2), a)
                    pill(p, ust + bh / 2 + 10, bw * 0.66f, 8f, 4f, b)
                }
            }
        }

        // Ne olduğu ve ne yapılacağı. Renk tek başına kalmaz: simgesi ve yazısı da var.
        private fun failed(m: Mood) {
            header()
            val tone = stateColor(m.tone, th)
            fun sign(x: Float, y: Float, r: Float) {
                dot(x, y, r, fade(mix(th.tile, tone, if (isLight) 0.14f else 0.26f), 0.95f))
                val b = m.icon ?: return
                box.set(x - r / 2, y - r / 2, x + r / 2, y + r / 2)
                c.drawBitmap(b, null, box, Paint(Paint.FILTER_BITMAP_FLAG or Paint.ANTI_ALIAS_FLAG).apply { colorFilter = PorterDuffColorFilter(bright(tone), PorterDuff.Mode.SRC_IN) })
            }
            val ust = p + 14
            val bh = h - ust - p
            if (w >= 230 && h < 200) {
                val r = min(26f, bh * 0.36f)
                val x = p + 2 * r + 14
                val room = w - p - x
                val z = if (wide(m.title, 17f, 600) > room) 15f else 17f
                val hint = if (m.hintShort != null && wide(m.hint, 12.5f) > room) m.hintShort else m.hint
                val lines = split(m.title, z, room)
                // Çok alçak kartta ipucu sığmaz, sebep kalır
                val both = lines.size * z * 1.25f + 18 <= bh + 14
                val y = ust + bh / 2 + 4
                val top = y - (lines.size * z * 1.25f + (if (both) 18 else 0)) / 2 + z * 0.85f
                sign(p + r, y, r)
                for (i in lines.indices) put(lines[i], x, top + i * z * 1.25f, z, ink, 600, max = room)
                if (both) put(hint, x, top + (lines.size - 1) * z * 1.25f + 20, 12.5f, soft, max = room)
                return
            }
            val narrow = w < 230
            val low = h < 200
            val z = if (narrow) 14f else 19f
            val room = w - 2 * p
            // Yüksek kartta yer var, uzun sebep yarım kalmasın
            val lines = split(m.title, z, room, most = if (low) 2 else 4)
            val under = if (low) emptyList() else split(m.hint, 13f, room, 400)
            val r = if (low) ((bh - lines.size * z * 1.25f - 10) / 2).coerceIn(9f, 17f) else if (narrow) 26f else 34f
            val gap = if (low) 6f else 14f
            val all = 2 * r + gap + lines.size * z * 1.25f + (if (low) 0 else under.size * 17 + 4)
            val y0 = ust + max(if (low) 4f else 6f, (bh - all) / 2 + 4)
            sign(w / 2, y0 + r, r)
            val y1 = y0 + 2 * r + gap + z * 0.9f
            for (i in lines.indices) put(lines[i], w / 2, y1 + i * z * 1.25f, z, ink, 600, CENTER, room)
            for (i in under.indices) put(under[i], w / 2, y1 + (lines.size - 1) * z * 1.25f + 22 + i * 17, 13f, soft, align = CENTER, max = room)
        }

        /** Yazıyı satırlara böler; sığmayanı son satırda kısalır. */
        private fun split(s: String, size: Float, room: Float, weight: Int = 600, most: Int = 2): List<String> {
            val words = s.split(' ').filter { it.isNotEmpty() }
            var n = 1
            while (n < words.size && wide(words.take(n + 1).joinToString(" "), size, weight) <= room) n++
            val rest = words.drop(n).joinToString(" ")
            return listOf(words.take(n).joinToString(" ")) + if (rest.isEmpty()) emptyList() else if (most == 2) listOf(rest) else split(rest, size, room, weight, most - 1)
        }

        private fun more(all: Int, shown: Int) = if (all > shown) "+${all - shown}" else ""

        private fun rows(v: List<RichItem>, x: Float, y: Float, bw: Float, bh: Float, cap: Float = 48f) {
            val n = min(v.size, max(1, (bh / 22).toInt()))
            val s = min(cap, bh / n)
            val bars = s >= 32
            val z = min(17f, max(13f, s * (if (bars) 0.38f else 0.58f)))
            for (i in 0 until n) {
                val o = if (bars) v[i].pct else null
                val yy = y + s * i + (if (o != null) s * 0.42f else s / 2) + z * 0.36f
                val e = put(textOf(v[i]), x + bw, yy, fit(textOf(v[i]), z, 600, bw * 0.62f), of(v[i].state) ?: ink, 600, RIGHT, bw * 0.62f)
                put(v[i].name, x, yy, max(12f, z * 0.82f), soft, max = bw - e - 8)
                if (o != null) bar(x, yy + 7, bw, o, of(v[i].state) ?: acc)
            }
        }

        private fun line(x: Float, y: Float, bw: Float, bh: Float, data: RichData, col: Int, wantPeak: Boolean) {
            val v = data.points ?: emptyList()
            val peak = data.peak ?: wantPeak
            if (data.style == "bars") { bars(x, y, bw, bh, v, data.mean, col, peak); return }
            val known = v.filterNotNull()
            val top = if (peak) 17f else 5f
            val all = bw - 9
            val step = all / max(1, v.size - 1)
            // Tek nokta varken sağda, "şimdi"nin yerinde durur
            val left = if (v.size == 1) x + all else x
            fun px(i: Float) = left + i * step
            fill.color = fade(stateColor("bad", th), 0.24f)
            for (i in v.indices) if (v[i] == null) c.drawRect(max(0f, px(i - 0.5f)), y + top, px(i + 0.5f) + 0.5f, y + bh, fill)
            if (known.isEmpty()) return
            val least = known.minOrNull()!!
            val most = known.maxOrNull()!!
            val low = if (least >= 0) least * 0.7 else least - (most - least) * 0.1
            val range = if (most - low > 0) most - low else 1.0
            fun py(a: Double) = y + bh - 6 - ((a - low) / range).toFloat() * (bh - 6 - top)
            val shade = LinearGradient(0f, y, 0f, y + bh, fade(col, 0.38f), fade(col, 0.02f), Shader.TileMode.CLAMP)
            var i = 0
            while (i < v.size) {
                if (v[i] == null) { i++; continue }
                val from = i
                while (i < v.size && v[i] != null) i++
                if (i - from == 1) { dot(px(from.toFloat()), py(v[from]!!), 1.6f, col); continue }
                val edge = Path()
                for (k in from until i) if (k == from) edge.moveTo(px(k.toFloat()), py(v[k]!!)) else edge.lineTo(px(k.toFloat()), py(v[k]!!))
                if (data.style == null) {
                val under = Path(edge)
                under.lineTo(px((i - 1).toFloat()), y + bh); under.lineTo(px(from.toFloat()), y + bh); under.close()
                fill.color = Color.BLACK; fill.shader = shade
                c.drawPath(under, fill)
                fill.shader = null
                }
                stroke.color = col; stroke.strokeWidth = 2.4f
                c.drawPath(edge, stroke)
            }
            data.mean?.let { meanLine(x, py(it), bw) }
            v.last()?.let { dot(px((v.size - 1).toFloat()), py(it), 7f, fade(col, 0.28f)); dot(px((v.size - 1).toFloat()), py(it), 3.6f, col) }
            if (!peak || known.size < 3) return
            val s = format(most)
            val half = wide(s, 12f, 600) / 2 + 3
            put(s, min(x + bw - half, max(x + half, px(v.indexOf(most).toFloat()))), py(most) - 6, 12f, soft, 600, CENTER)
        }

        private fun meanLine(x: Float, y: Float, bw: Float) {
            stroke.color = fade(ink, 0.55f); stroke.strokeWidth = 1.2f
            var a = x + 4
            while (a < x + bw - 4) { c.drawLine(a, y, min(a + 4.8f, x + bw - 4), y, stroke); a += 9.6f }
        }

        // Çubuklar dar karta sığmazsa komşu okumalar birleşir; birleşenlerin en yükseği kalır
        private fun bars(x: Float, y: Float, bw: Float, bh: Float, v: List<Double?>, mean: Double?, col: Int, peak: Boolean) {
            val known = v.filterNotNull()
            if (known.isEmpty()) return
            val top = if (peak) 19f else 5f
            val all = bw - 10
            val room = max(1, (all / 7).toInt())
            val each = max(1, (v.size + room - 1) / room)
            val list = ArrayList<Double?>()
            var end = v.size
            while (end > 0) { list.add(0, v.subList(max(0, end - each), end).filterNotNull().maxOrNull()); end -= each }
            list[list.size - 1] = v.last()
            val most = known.maxOrNull()!!
            val least = known.minOrNull()!!
            val low = if (least >= 0) 0.0 else least - (most - least) * 0.1
            val range = if (most - low > 0) most - low else 1.0
            fun tall(a: Double) = max(3f, ((a - low) / range).toFloat() * (bh - top - 3))
            // Az okuma varken çubuklar sağda, "şimdi"nin yerinde toplanır
            val b = min(all / list.size, 16f)
            fun px(i: Int) = x + 5 + all - (list.size - i) * b
            for (i in list.indices) {
                val a = list[i]
                if (a != null) pill(px(i), y + bh - tall(a), b - 2, tall(a) + 4, 2f, fade(col, if (i == list.size - 1) 1f else 0.62f))
                else { fill.color = fade(stateColor("bad", th), 0.24f); c.drawRect(px(i), y + top, px(i) + b - 2, y + bh, fill) }
            }
            if (mean != null) meanLine(x, y + bh - tall(mean), bw)
            val at = list.indexOf(most)
            if (!peak || known.size < 3 || at < 0) return
            val s = format(most)
            val half = wide(s, 12f, 600) / 2 + 3
            put(s, min(x + bw - half, max(x + half, px(at) + b / 2)), y + bh - tall(most) - 4, 12f, soft, 600, CENTER)
        }

        private fun nothing(data: RichData) {
            header()
            val r = min(16f, h * 0.12f)
            light(w / 2, h / 2 - 2, r, "good")
            put(data.empty ?: I18n.t("Nothing here"), w / 2, h / 2 + r * 1.5f + 20, 13.5f, soft, align = CENTER, max = w - 2 * p)
        }

        // ---- düzenler ----

        // Durum, en önemli değerler ve gidiş tek kartta. Kart küçülünce önce grafik ve ayrıntılar gider.
        private fun summary(data: RichData) {
            val rings = data.items.filter { it.pct != null }
            val texts = data.items.filter { it.pct == null }
            val ust = p + 24
            header(data.state ?: "good", if (w >= 230) data.status ?: "" else "", of(data.state)?.let { bright(it) })
            val pts = data.points ?: emptyList()
            val hasLine = pts.size > 1
            val number = pts.lastOrNull { it != null }?.let { "${format(it)} ${data.unit ?: ""}".trim() } ?: "—"
            fun caption(x: Float, y: Float, bw: Float) {
                val e = put(number, x + bw, y, 13f, ink, 600, RIGHT, bw * 0.6f)
                put(data.numberName ?: "", x, y, 12.5f, soft, max = bw - e - 8)
            }
            if (w < 230) {
                val tall = hasLine && h >= 200
                val r = if (tall || rings.isEmpty()) rings + texts else rings
                if (r.isNotEmpty()) rows(r, p, ust, w - 2 * p, h - ust - p + 6 - (if (tall) 74 else 0), 46f)
                if (tall) { caption(p, h - 62, w - 2 * p); line(1f, h - 54, w - 2, 54f, data, acc, false) }
                return
            }
            val roomy = w >= 430
            val low = h < 200
            val graph = hasLine && (roomy || !low)
            val side = roomy && (if (low) graph else texts.isNotEmpty() && rings.isNotEmpty())
            val w0 = if (side) (w - 2 * p) * 0.56f else w - 2 * p
            fun cells(x: Float, y: Float, bw: Float, bh: Float, cols: Int) {
                val m = min(texts.size, cols * max(1, (bh / 40).toInt()))
                if (m == 0) return
                val used = (m + cols - 1) / cols
                for (i in 0 until m) {
                    val tx = x + bw / cols * (i % cols)
                    val q = y + (i / cols) * min(52f, bh / used) + 17
                    val s = textOf(texts[i])
                    put(s, tx, q, fit(s, 17f, 600, bw / cols - 10, 13f), of(texts[i].state) ?: ink, 600, max = bw / cols - 8)
                    put(texts[i].name, tx, q + 16, 12f, soft, max = bw / cols - 8)
                }
            }
            var size = -26f
            if (rings.isNotEmpty()) {
                val room = if (low) h - ust - p - 13 else if (roomy) min(104f, h * 0.32f) else min(74f, h * 0.27f)
                val n = min(rings.size, max(1, (w0 / 74).toInt()))
                val step = w0 / n
                size = min(room, min(step - 14, 120f))
                for (i in 0 until n) {
                    val x = p + step * (i + 0.5f)
                    ring(x, ust + size / 2, size, rings[i])
                    put(rings[i].name, x, ust + size + 16, 12.5f, soft, align = CENTER, max = step - 6)
                }
            } else if (low) cells(p, ust, w0, h - ust - p + 6, max(1, (w0 / 92).toInt()))
            if (low) {
                if (!graph) return
                val x = p + w0 + 16
                val b = w - x
                caption(x, ust + 8, b - p)
                line(x, ust + 16, b - 1, h - ust - 17, data, acc, false)
                return
            }
            if (side) cells(p + w0 + 20, ust + 4, w - 2 * p - w0 - 20, size + 18, 2)
            var y0 = ust + size + 30
            if (!side && texts.isNotEmpty()) {
                cells(p, y0, w - 2 * p, if (graph) 40f else h - y0 - p, min(texts.size, max(1, ((w - 2 * p) / 92).toInt())))
                y0 += 48
            }
            if (graph && h - y0 > 44) { caption(p, y0 + 14, w - 2 * p); line(1f, y0 + 20, w - 2, h - y0 - 21, data, acc, false) }
        }

        private fun values(v: List<RichItem>) {
            val ust = p + 22
            val bh = h - ust - p + 6
            var cols = 0; var cw = 0f; var ch = 0f; var best = 0f
            for (s in 1..min(6, v.size)) {
                val a = (w - 2 * p + 14) / s
                val b = bh / ((v.size + s - 1) / s)
                if (a < 84 || b < 56) continue
                val zz = min(b * 0.4f, min(a * 0.26f, 40f))
                if (cols == 0 || zz > best * 1.03f) { cols = s; cw = a; ch = b; best = zz }
            }
            if (cols == 0 || w < 230) {
                val n = min(v.size, max(1, (bh / 22).toInt()))
                if (w >= 310 && v.size > n) {
                    val a = (min(v.size, n * 2) + 1) / 2
                    val bw = (w - 2 * p - 24) / 2
                    header(right = more(v.size, 2 * n))
                    rows(v.take(a), p, ust, bw, bh)
                    rows(v.drop(a).take(a), p + bw + 24, ust, bw, bh)
                } else { header(right = more(v.size, n)); rows(v, p, ust, w - 2 * p, bh) }
                return
            }
            header()
            var z = best
            for (i in v) z = min(z, fit(textOf(i), best, 600, cw - 16, 15f))
            val block = z * 0.75f + 29
            for (i in v.indices) {
                val x = p + cw * (i % cols)
                val y = ust + ch * (i / cols) + (ch - block) / 2 + z * 0.75f
                put(textOf(v[i]), x, y, z, of(v[i].state) ?: ink, 600, max = cw - 14)
                put(v[i].name, x, y + 17, 12.5f, soft, max = cw - 14)
                v[i].pct?.let { bar(x, y + 24, cw - 14, it, of(v[i].state) ?: acc) }
            }
        }

        // Yalnız oranı olan değerler halka olur; halka sığmazsa çubuklu görünüme düşer
        private fun rings(all: List<RichItem>) {
            val v = all.filter { it.pct != null }
            val ust = p + 22
            val bh = h - ust - p + 8
            var cols = 0; var lines = 0; var size = 0f
            for (s in 1..v.size) {
                val r = (v.size + s - 1) / s
                val a = min((w - 2 * p) / s - 12, min(bh / r - 22, 130f))
                if (a >= 46 && (cols == 0 || a > size)) { cols = s; lines = r; size = a }
            }
            if (cols == 0) { values(all); return }
            header()
            val cw = (w - 2 * p) / cols
            val ch = bh / lines
            for (i in v.indices) {
                val row = i / cols
                val here = if (row == lines - 1) v.size - row * cols else cols
                val x = p + cw * (i % cols + 0.5f) + (cols - here) * cw / 2
                val y = ust + ch * row + (ch - size - 18) / 2 + size / 2
                ring(x, y, size, v[i])
                put(v[i].name, x, y + size / 2 + 15, 12.5f, soft, align = CENTER, max = cw - 4)
            }
        }

        private fun list(v: List<RichItem>) {
            val ust = p + 22
            val bh = h - ust - p + 8
            val two = w < 230 && bh >= 170 && v.any { textOf(it).isNotEmpty() }
            val n = min(v.size, max(1, (bh / (if (two) 44 else 24) + 0.02f).toInt()))
            val s = min(if (two) 56f else 50f, bh / n)
            val z = min(17f, max(13f, s * (if (two) 0.31f else 0.42f)))
            val marks = v.any { of(it.state) != null }
            header(right = if (v.size > n) more(v.size, n) else v.size.toString())
            for (i in 0 until n) {
                val y = ust + s * i + s / 2
                val col = of(v[i].state)
                if (i > 0 && s >= 30) { fill.color = fade(sub, 0.2f); c.drawRect(p, ust + s * i, w - p, ust + s * i + 1, fill) }
                var x = p
                if (marks) { if (col != null) pill(p, y - s * 0.27f, 3f, s * 0.54f, 1.5f, col); x += 12 }
                val t = textOf(v[i])
                if (two) {
                    put(v[i].name, x, if (t.isNotEmpty()) y - 1 else y + z * 0.36f, z, ink, 600, max = w - p - x)
                    if (t.isNotEmpty()) put(t, x, y + 15, 12.5f, if (col != null) bright(col) else soft, max = w - p - x)
                    continue
                }
                val e = if (t.isEmpty() || w < 230) 0f
                    else (if (col != null) badge(t, w - p, y, col, w * 0.4f) else put(t, w - p - 8, y + 4.4f, 12.5f, soft, align = RIGHT, max = w * 0.4f) + 8) + 10
                put(v[i].name, x, y + z * 0.36f, z, ink, if (col == null) 400 else 600, max = w - p - x - e)
            }
        }

        private fun graph(data: RichData) {
            val v = data.points ?: emptyList()
            val known = v.filterNotNull()
            val col = of(data.state) ?: acc
            val roomy = w >= 230
            header(right = if (roomy) data.span ?: "" else "")
            val now = if (known.isNotEmpty()) format(known.last()) else "—"
            val gone = v.isNotEmpty() && v.last() == null
            val unit = data.unit
            val z = fit("$now ${unit ?: ""}", min(h * 0.22f, if (roomy) 52f else 32f), 600, if (roomy) w * 0.5f else w - 2 * p, 18f)
            val y = p + 22 + z * 0.78f
            val e = put(now, p, y, z, if (gone) soft else ink, 600, max = w - 2 * p)
            if (unit != null) put(unit, p + e + 5, y, max(12f, z * 0.42f), soft, max = max(10f, w - 2 * p - e - 5))
            if (roomy) {
                if (known.size < v.size) badge(I18n.t(if (gone) "no data" else "gaps"), w - p, y - 5, stateColor("bad", th), w * 0.3f)
                else if (known.size > 1) put(I18n.t("average {0}", format(known.average())), w - p, y, 12.5f, soft, align = RIGHT, max = w / 2 - p)
            }
            if (v.isNotEmpty()) line(1f, y + (if (roomy) 4 else 8), w - 2, h - y - (if (roomy) 5 else 9), data, col, roomy)
        }

        private fun picture(data: RichData, whole: Boolean) {
            val pic = data.image
            if (pic == null) {
                header()
                put(data.empty ?: I18n.t("No picture yet"), w / 2, h / 2 + 5, 13.5f, soft, align = CENTER, max = w - 2 * p)
                return
            }
            val soften = Paint(Paint.FILTER_BITMAP_FLAG).apply { if (old != null) colorFilter = GRAY }
            fun place(k: Float) {
                box.set((fw - pic.width * k) / 2, (fh - pic.height * k) / 2, (fw + pic.width * k) / 2, (fh + pic.height * k) / 2)
                c.drawBitmap(pic, null, box, soften)
            }
            place(max(fw / pic.width, fh / pic.height))
            // Sığdırınca kenarda kalan boşluk, resmin kararmış haliyle dolar
            if (whole) { fill.color = Color.argb(168, 0, 0, 0); c.drawRect(0f, 0f, fw, fh, fill); place(min(fw / pic.width, fh / pic.height)) }
            fill.color = Color.BLACK
            // Yuvarlamadan gelen yarım piksel, düğme varmış gibi sayılmasın
            val beside = fw > w + 1 || fh > h + 1
            val from = h - (if (beside) 70 else 60)
            fill.shader = LinearGradient(0f, from, 0f, fh, Color.TRANSPARENT, Color.argb(if (beside) 217 else 204, 0, 0, 0), Shader.TileMode.CLAMP)
            c.drawRect(0f, from, fw, fh, fill)
            fill.shader = null
            put(title, p, if (fh > h) h - 12 else h - p + 4, if (w < 200) 14f else 16f, Color.WHITE, 600, max = if (beside) w - p - 8 else w - 2 * p)
            val note = (if (old == null) data.note else if (w < 230) old.ageShort else old.age) ?: return
            val lamp = Color.parseColor(if (old == null) "#4ADE80" else "#FFC36B")
            val e = min(w - 20, wide(note, 12f, 600) + 30)
            if (beside) {
                pill(10f, 10f, e, 24f, 12f, Color.argb(158, 0, 0, 0))
                dot(23f, 22f, 3.5f, lamp)
                put(note, 33f, 26.3f, 12f, Color.WHITE, 600, max = e - 30)
                return
            }
            pill(w - 10 - e, 10f, e, 24f, 12f, Color.argb(158, 0, 0, 0))
            dot(w - 10 - e + 13, 22f, 3.5f, lamp)
            put(note, w - 20, 26.3f, 12f, Color.WHITE, 600, RIGHT, e - 30)
        }

        // ---- dokunulan satırlar: hepsi parmakla basılacak yükseklikte

        private fun touchList(v: List<RichItem>, id: String) {
            val ust = p + 18
            val bh = h - ust - 8
            val n = min(v.size, max(1, (bh / CardButtons.TOUCH + 0.05f).toInt()))
            val s = min(52f, bh / n)
            header(right = if (v.size > n) more(v.size, n) else v.size.toString())
            for (i in 0 until n) {
                val key = CardRuns.row(id, v[i].key)
                val done = CardRuns.state(key) == "ok"
                val y = ust + s * i + s / 2
                val x = p + 37
                if (i > 0) { fill.color = fade(sub, 0.2f); c.drawRect(x, ust + s * i, w - p, ust + s * i + 1, fill) }
                val col = if (done) null else of(v[i].state)
                val t = textOf(v[i])
                val e = if (t.isEmpty() || w < 230) 0f
                    else (if (col != null) badge(t, w - p, y, col, w * 0.4f) else put(t, w - p - 8, y + 4.4f, 12.5f, soft, align = RIGHT, max = w * 0.4f) + 8) + 10
                val u = put(v[i].name, x, y + 5.5f, 15f, if (done) soft else ink, if (col == null) 400 else 600, max = w - p - x - e)
                if (done) { fill.color = soft; c.drawRect(x, y, x + u, y + 1.5f, fill) }
                marks.add(Mark(key, v[i].key, true, RectF(p, y - 11, p + 22, y + 11), RectF(p - 2, y - s / 2, w - p + 2, y + s / 2)))
            }
        }

        private fun touchStatus(v: List<RichItem>, id: String) {
            val edge = if (w < 200) 12f else 18f
            val list = CardRuns.keep(id, v.sortedBy { rank(it.state) })
            val bad = v.count { of(it.state) != null }
            val worst = v.minByOrNull { rank(it.state) }!!.state ?: "wait"
            val brief = when {
                bad == 1 -> I18n.t("1 problem")
                bad > 1 -> I18n.t("{0} problems", bad)
                worst == "good" -> I18n.t("All good")
                else -> I18n.t("Checking")
            }
            val ust = p + 18
            val bh = h - ust - 8
            val n = min(list.size, max(1, (bh / CardButtons.TOUCH + 0.05f).toInt()))
            val s = min(56f, bh / n)
            val rest = more(list.size, n)
            val slim = w < 230
            header(right = if (slim) rest else if (rest.isNotEmpty()) "$brief, $rest" else brief, rightColor = if (bad > 0 && !slim) bright(stateColor(worst, th)) else null)
            for (i in 0 until n) {
                val key = CardRuns.row(id, list[i].key)
                val state = CardRuns.state(key)
                val it = if (state == "run") RichItem(list[i].name, I18n.t("Working"), "wait", null) else list[i]
                val asking = state == "ask"
                val y = ust + s * i + s / 2
                val x = edge + (if (slim) 26 else 38)
                val q = if (asking) 88f else 44f
                val end = w - edge - q - 6
                val col = of(it.state)
                light(edge + (if (slim) 9 else 15), y, if (slim) 5f else 10f, it.state)
                val t = it.value ?: ""
                val e = if (slim || asking || t.isEmpty()) 0f
                    else (if (col != null) badge(t, end, y, col, w * 0.3f) else put(t, end - 8, y + 4.4f, 12.5f, soft, align = RIGHT, max = w * 0.3f) + 8) + 8
                if (!slim || !asking) put(it.name, x, y + 5.5f, if (slim) 13f else 15f, ink, if (col == null) 400 else 600, max = end - x - e)
                val tall = min(s, 48f)
                val left = w - edge - q + 4
                marks.add(Mark(key, list[i].key, false, RectF(left, y - tall / 2 + 2, left + q, y + tall / 2 - 2), RectF(left - 4, y - s / 2, left + q, y + s / 2)))
            }
        }

        // Sorunlular hep önde ve rozetli, sağlamlar sessiz
        private fun status(v: List<RichItem>) {
            val list = v.sortedBy { rank(it.state) }
            val bad = list.filter { of(it.state) != null }
            val worst = list[0].state ?: "wait"
            val brief = when {
                bad.size == 1 -> I18n.t("1 problem")
                bad.size > 1 -> I18n.t("{0} problems", bad.size)
                worst == "good" -> I18n.t("All good")
                else -> I18n.t("Checking")
            }
            if (v.size == 1 || (w < 230 && h < 200)) {
                val one = v.size == 1
                val a = if (one) v[0].value ?: brief else brief
                val b = if (!one) (if (bad.isNotEmpty()) bad else list).joinToString(", ") { it.name } else if (!v[0].name.equals(title, true)) v[0].name else ""
                header()
                if (w > h * 1.5f) {
                    val r = min(h * 0.17f, 40f)
                    val x = p + r * 3 + 16
                    val y = h / 2 + 10
                    val z = fit(a, 28f, 600, w - p - x, 14f)
                    light(p + r * 1.5f, y, r, worst)
                    put(a, x, y + z * 0.35f - (if (b.isNotEmpty()) 8 else 0), z, ink, 600, max = w - p - x)
                    if (b.isNotEmpty()) put(b, x, y + z * 0.35f + 12, 13f, soft, max = w - p - x)
                } else {
                    val r = min(h * 0.13f, min(w * 0.15f, 42f))
                    val z = fit(a, if (h > 200) 22f else 17f, 600, w - 2 * p, 13f)
                    val y = if (b.isNotEmpty()) h / 2 - 4 else h / 2 + 1
                    light(w / 2, y, r, worst)
                    val yy = if (h > 200) y + r * 1.5f + 34 else h - p - (if (b.isNotEmpty()) 13 else 0)
                    put(a, w / 2, yy, z, ink, 600, CENTER, w - 2 * p)
                    if (b.isNotEmpty()) put(b, w / 2, yy + 17, 12f, soft, align = CENTER, max = w - 2 * p)
                }
                return
            }
            val ust = p + 24
            val bh = h - ust - p + 8
            val cols = if (w >= 430 && v.size * 32 > bh) 2 else 1
            val cw = (w - 2 * p - (cols - 1) * 28) / cols
            var lines = (v.size + cols - 1) / cols
            var s = bh / lines
            if (s < 25) { lines = max(1, (bh / 25).toInt()); s = bh / lines }
            s = min(s, 54f)
            val n = min(v.size, lines * cols)
            val rest = more(v.size, n)
            header(right = if (w < 230) rest else if (rest.isNotEmpty()) "$brief, $rest" else brief, rightColor = if (bad.isNotEmpty() && w >= 230) bright(stateColor(worst, th)) else null)
            for (i in 0 until n) {
                val it = list[i]
                val x = p + (cw + 28) * (i / lines)
                val y = ust + s * (i % lines) + s / 2
                val r = min(11f, s * 0.25f)
                val z = min(17f, max(13f, s * 0.4f))
                val col = of(it.state)
                light(x + r * 1.5f, y, r, it.state)
                val t = it.value ?: ""
                val e = if (w < 230 || t.isEmpty()) 0f
                    else if (col != null) badge(t, x + cw, y, col, cw * 0.42f) + 10
                    else put(t, x + cw - 8, y + 4.4f, 12.5f, soft, align = RIGHT, max = cw * 0.42f) + 18
                put(it.name, x + r * 3 + 9, y + z * 0.36f, z, ink, if (col == null) 400 else 600, max = cw - r * 3 - 9 - e)
            }
        }
    }

}

private const val LEFT = 0
private const val CENTER = 1
private const val RIGHT = 2
private val REGULAR: Typeface get() = CardLook.regular
private val MEDIUM: Typeface get() = CardLook.medium
private val BOLD: Typeface get() = CardLook.bold
