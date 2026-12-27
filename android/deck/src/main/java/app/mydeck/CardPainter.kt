package app.mydeck

import android.graphics.Bitmap
import android.graphics.BitmapShader
import android.graphics.BlurMaskFilter
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.LinearGradient
import android.graphics.Matrix
import android.graphics.Paint
import android.graphics.PorterDuff
import android.graphics.PorterDuffXfermode
import android.graphics.RectF
import android.graphics.Shader
import kotlin.math.max
import kotlin.math.min

// Kart zeminini ve çerçevesini seçilen stile göre çizer.
// Bilgisayardaki karşılığı Editor/CardPaint.cs; biri değişirse öbürü de değişmeli.
class CardPainter(private val d: Float) {
    companion object {
        val STYLES = setOf("flat", "outline", "gloss", "shadow", "frost")

        fun lum(c: Int): Float = (0.299f * Color.red(c) + 0.587f * Color.green(c) + 0.114f * Color.blue(c)) / 255f

        fun isLight(th: Theme) = lum(th.tile) > 0.55f

        fun styled(th: Theme) = CardLook.now != null || th.style != null || th.line > 1f

        fun mix(a: Int, b: Int, k: Float): Int = Color.rgb(
            (Color.red(a) + (Color.red(b) - Color.red(a)) * k).toInt(),
            (Color.green(a) + (Color.green(b) - Color.green(a)) * k).toInt(),
            (Color.blue(a) + (Color.blue(b) - Color.blue(a)) * k).toInt(),
        )

        fun withAlpha(c: Int, a: Float): Int =
            Color.argb((a.coerceIn(0f, 1f) * 255).toInt(), Color.red(c), Color.green(c), Color.blue(c))

        // Duvar kâğıdının küçük, bulanık kopyası. Bir kez hazırlanır.
        fun blurred(src: Bitmap): Bitmap? = try {
            val w = 160
            val h = max(1, (160f * src.height / src.width).toInt())
            var cur = src
            while (cur.width / 2 >= w && cur.height / 2 >= h) {
                val next = Bitmap.createScaledBitmap(cur, cur.width / 2, cur.height / 2, true)
                if (cur !== src) cur.recycle()
                cur = next
            }
            val small = Bitmap.createScaledBitmap(cur, w, h, true)
            if (cur !== src && cur !== small) cur.recycle()
            var px = IntArray(w * h)
            small.getPixels(px, 0, w, 0, 0, w, h)
            if (small !== src) small.recycle()
            repeat(3) { px = box(px, w, h, 1, 0); px = box(px, w, h, 0, 1) }
            for (i in px.indices) {
                val c = px[i]
                val l = lum(c) * 255
                fun s(v: Int) = (l + (v - l) * 1.35f).toInt().coerceIn(0, 255)
                px[i] = Color.rgb(s(Color.red(c)), s(Color.green(c)), s(Color.blue(c)))
            }
            Bitmap.createBitmap(px, w, h, Bitmap.Config.ARGB_8888)
        } catch (_: Throwable) { null }

        private fun box(px: IntArray, w: Int, h: Int, dx: Int, dy: Int): IntArray {
            val out = IntArray(px.size)
            for (y in 0 until h) for (x in 0 until w) {
                var r = 0; var g = 0; var b = 0
                for (k in -3..3) {
                    val c = px[(y + dy * k).coerceIn(0, h - 1) * w + (x + dx * k).coerceIn(0, w - 1)]
                    r += Color.red(c); g += Color.green(c); b += Color.blue(c)
                }
                out[y * w + x] = Color.rgb(r / 7, g / 7, b / 7)
            }
            return out
        }
    }

    private val fill = Paint(Paint.ANTI_ALIAS_FLAG or Paint.FILTER_BITMAP_FLAG)
    private val stroke = Paint(Paint.ANTI_ALIAS_FLAG).apply { style = Paint.Style.STROKE }
    private val clear = Paint(Paint.ANTI_ALIAS_FLAG).apply { xfermode = PorterDuffXfermode(PorterDuff.Mode.CLEAR) }
    private val box = RectF()
    private val m = Matrix()
    private val shaders = HashMap<String, Shader>()

    private var frost: BitmapShader? = null
    private var frostW = 1
    private var frostH = 1
    private var wall = false
    private var frostOn = false
    private var viewW = 1
    private var viewH = 1

    fun setFrost(b: Bitmap?) {
        frost = b?.let { BitmapShader(it, Shader.TileMode.CLAMP, Shader.TileMode.CLAMP) }
        if (b != null) { frostW = b.width; frostH = b.height }
    }

    // Kart çizilmeden önce çağrılır; kullanılacak saydamlığı döndürür.
    fun begin(th: Theme, wall: Boolean, frostOn: Boolean, w: Int, h: Int, base: Int): Int {
        this.wall = wall; this.frostOn = frostOn; viewW = w; viewH = h
        // Açık kartlarda koyu yazı, koyu duvar kâğıdının üstünde kaybolmasın.
        return if (wall && th.style != null && isLight(th)) max(base, 204) else base
    }

    fun fill(c: Canvas, r: RectF, th: Theme, color: Int, alpha: Int, own: Boolean = false) {
        val look = CardLook.now
        if (look == null) fillIn(c, r, th, color, alpha, own, th.radius, null)
        else look.outside(c) { fillIn(c, it, th, color, alpha, own || look.back != null || look.opacity != null, look.radius, look) }
    }

    private fun fillIn(c: Canvas, r: RectF, th: Theme, color: Int, alpha: Int, own: Boolean, rad: Float, look: CardLook?) {
        fun paint(c: Canvas, r: RectF, rad: Float, color: Int, alpha: Int) {
            if (look != null) look.paint(c, r, fill, color, alpha) else solid(c, r, rad, color, alpha)
        }
        val shine = if (isLight(th)) Color.WHITE else th.text
        fill.shader = null
        when (if (own && th.style == "outline") null else th.style) {
            "outline" -> {
                if (!wall) return
                paint(c, r, rad, color, if (isLight(th)) 158 else 56)
            }
            "gloss" -> {
                paint(c, r, rad, color, alpha)
                fill.color = Color.BLACK
                // Beyaz kartta beyaz parlama görünmez; onun yerine alt taraf hafifçe koyulaşır.
                fill.shader =
                    if (isLight(th)) grad(r.top + r.height() * 0.3f, r.bottom, withAlpha(th.sub, 0f), withAlpha(th.sub, 0.24f))
                    else grad(r.top, r.top + r.height() * 0.62f, withAlpha(shine, 0.2f), withAlpha(shine, 0f))
                c.drawRoundRect(r, rad, rad, fill)
                fill.shader = null
            }
            "shadow" -> paint(c, r, rad, if (isLight(th)) color else mix(color, Color.WHITE, 0.07f), alpha)
            "frost" -> {
                val base = mix(if (look?.back != null) th.tile else color, shine, 0.1f)
                val f = frost
                if (!wall || !frostOn || f == null || look?.back == "gradient" || look?.back == "image") { paint(c, r, rad, base, alpha); return }
                m.setScale(viewW.toFloat() / frostW, viewH.toFloat() / frostH)
                f.setLocalMatrix(m)
                fill.color = Color.BLACK
                fill.shader = f
                c.drawRoundRect(r, rad, rad, fill)
                fill.shader = null
                // Karartma ile kart rengi tek katmanda birleşir: eski tabletlerde bir çizim eksilir.
                val a1 = th.dim.coerceIn(0f, 0.9f)
                val a2 = if (isLight(th)) max(0.76f, alpha / 255f * 0.77f) else alpha / 255f * 0.77f
                val a = 1f - (1f - a1) * (1f - a2)
                solid(c, r, rad, mix(Color.rgb(4, 5, 9), base, if (a <= 0f) 1f else a2 / a), (a * 255).toInt())
            }
            else -> paint(c, r, rad, color, alpha)
        }
    }

    // accent: kartın kendi rengi var. on: düğme şu an açık.
    fun border(c: Canvas, r: RectF, th: Theme, color: Int, accent: Boolean, on: Boolean, alpha: Int) {
        val look = CardLook.now
        if (look == null) { borderIn(c, r, th, color, accent, on, alpha, th.radius); return }
        if (look.line == 0) return
        look.outside(c) {
            if (look.line == null && look.lineColor == null) borderIn(c, it, th, color, accent, on, alpha, look.radius)
            else {
                // Kullanıcının seçtiği renk ve kalınlık olduğu gibi çizilir, stil karışmaz
                val unit = max(1f, d)
                val width = unit * (look.line?.toFloat() ?: max(1f, if (th.style == "outline" && th.line <= 1f) 1.5f else th.line))
                if (th.style == "gloss") glint(c, it, look.radius, width)
                val h = width / 2
                box.set(it.left + h, it.top + h, it.right - h, it.bottom - h)
                val rad = max(0f, look.radius - h)
                stroke.strokeWidth = width
                stroke.color = look.lineColor ?: color
                c.drawRoundRect(box, rad, rad, stroke)
            }
        }
    }

    private fun borderIn(c: Canvas, r: RectF, th: Theme, color: Int, accent: Boolean, on: Boolean, alpha: Int, radius: Float) {
        val unit = max(1f, d)
        val thick = th.line > 1.5f
        val shine = if (isLight(th)) Color.WHITE else th.text
        var width = unit * th.line
        var col = color
        var a = if (alpha < 255) (90 + alpha * 0.6f).toInt().coerceAtMost(255) else 255
        when (th.style) {
            "flat", "shadow" -> if (!on && !thick) return
            "outline" -> {
                width = unit * (th.line + 0.5f)
                if (!accent && !thick) col = mix(color, th.sub, 0.45f)
                a = 255
            }
            "gloss" -> if (!accent && !thick) col = mix(color, shine, 0.24f)
            "frost" -> if (!accent && !thick) { col = shine; a = 76 }
        }
        if (on || thick) a = 255
        val h = width / 2
        box.set(r.left + h, r.top + h, r.right - h, r.bottom - h)
        val rad = max(0f, radius - h)
        if (th.style == "gloss") glint(c, r, radius, width)
        stroke.strokeWidth = width
        stroke.color = col
        stroke.alpha = a
        c.drawRoundRect(box, rad, rad, stroke)
        stroke.alpha = 255
    }

    private fun glint(c: Canvas, r: RectF, radius: Float, width: Float) {
        val unit = max(1f, d)
        val i = width + unit / 2
        val rad = max(0f, radius - i)
        stroke.strokeWidth = unit
        stroke.color = Color.BLACK
        stroke.shader = grad(r.top, r.top + min(r.height() * 0.3f, 22 * d), Color.argb(66, 255, 255, 255), Color.argb(0, 255, 255, 255))
        c.drawRoundRect(RectF(r.left + i, r.top + i, r.right - i, r.bottom - i), rad, rad, stroke)
        stroke.shader = null
    }

    // Gölgeler sayfa resmine bir kez çizilir; kartların içi temizlenir ki saydam kart kararmasın.
    fun shadows(c: Canvas, rects: List<Pair<RectF, Float>>, th: Theme) {
        fill.shader = null
        fill.color = Color.BLACK
        fill.alpha = if (isLight(th)) 66 else 190
        fill.maskFilter = BlurMaskFilter(9 * d, BlurMaskFilter.Blur.NORMAL)
        for ((r, rad) in rects) { box.set(r); box.offset(0f, 4 * d); c.drawRoundRect(box, rad, rad, fill) }
        fill.maskFilter = null
        fill.alpha = 255
        for ((r, rad) in rects) c.drawRoundRect(r, rad, rad, clear)
    }

    private fun solid(c: Canvas, r: RectF, rad: Float, color: Int, alpha: Int) {
        fill.color = color
        fill.alpha = alpha
        c.drawRoundRect(r, rad, rad, fill)
        fill.alpha = 255
    }

    private fun grad(y0: Float, y1: Float, a: Int, b: Int): Shader {
        val key = "${y0.toInt()}|${y1.toInt()}|$a"
        shaders[key]?.let { return it }
        if (shaders.size > 64) shaders.clear()
        return LinearGradient(0f, y0, 0f, y1, a, b, Shader.TileMode.CLAMP).also { shaders[key] = it }
    }
}
