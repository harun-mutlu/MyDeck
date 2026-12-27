package app.mydeck

import android.graphics.Bitmap
import android.graphics.BitmapShader
import android.graphics.Canvas
import android.graphics.LinearGradient
import android.graphics.Matrix
import android.graphics.Paint
import android.graphics.RectF
import android.graphics.Shader
import android.graphics.Typeface
import kotlin.math.abs
import kotlin.math.cos
import kotlin.math.sin

// Tek bir kartın kendi görünümü. Renkleri bilgisayar hesaplar, burada yalnız çizilir.
// Yazı boyu, kartın içini daha küçük bir alana çizip büyüterek sağlanır; düzenler sığmayı kendileri ayarlar.
// Bilgisayardaki karşılığı CardLook.cs; biri değişirse öbürü de değişmeli.
class CardLook(
    page: Theme, tile: Int, text: Int, sub: Int, style: String?, val radius: Float,
    val back: String?, private val c1: Int, private val c2: Int, private val angle: Int, private val image: Bitmap?,
    val opacity: Float?, val lineColor: Int?, val line: Int?,
    val textScale: Float, val weight: String?, val align: String?, val hide: Boolean, val place: String?,
    kind: String, private val density: Float,
) {
    private val inner = kind in LiveRenderer.KINDS || kind in setOf("media", "clock", "timer", "weather", "plugin")
    private val plugin = kind == "plugin"

    // Düğme ve kaydırıcıda yalnız yazı büyür, simgenin kendi ayarı var
    val scale = if (inner) textScale else 1f
    val noTitle = hide && kind != "clock" && kind != "media"

    /** Kartın çizileceği tema; içerik büyütülüyorsa köşesi de ona göre küçültülmüştür. */
    val theme = Theme(page.bg, tile, page.border, text, sub, page.accent, page.press, radius / scale, page.gap, page.pad,
        page.wall, page.dim, page.glass, style, line?.toFloat() ?: page.line)

    private val real = RectF()
    private var shift = 0f
    private var made: Shader? = null
    private var madeW = 0f
    private var madeH = 0f
    private val place0 = Matrix()

    /** r kartın yeriyle gelir, içeriğin çizileceği alanla çıkar. */
    fun enter(c: Canvas, r: RectF, picture: Boolean = false) {
        now = this
        real.set(r)
        shift = if (hide && plugin && !picture) 18 * density else 0f
        if (scale != 1f || shift != 0f) {
            c.translate(r.left, r.top); c.scale(scale, scale); c.translate(-r.left, -r.top - shift)
        }
        r.set(r.left, r.top, r.left + r.width() / scale, r.top + r.height() / scale + shift)
    }

    fun leave() { now = null }

    /** Zemin ve çerçeve büyütülmemiş ölçüyle çizilsin diye kartın dışındaki ölçeğe döner. */
    fun outside(c: Canvas, draw: (RectF) -> Unit) {
        c.save()
        if (scale != 1f || shift != 0f) {
            c.translate(real.left, real.top + shift); c.scale(1 / scale, 1 / scale); c.translate(-real.left, -real.top)
        }
        draw(real)
        c.restore()
    }

    /** İçeriğin ölçüsündeki alanı ekrandaki yerine çevirir. */
    fun toReal(q: RectF) {
        fun x(v: Float) = real.left + (v - real.left) * scale
        fun y(v: Float) = real.top + (v - real.top - shift) * scale
        q.set(x(q.left), y(q.top), x(q.right), y(q.bottom))
    }

    fun realOf(out: RectF) = out.set(real)

    /** Kartın kendi zeminini basar; yoksa verilen rengi. */
    fun paint(c: Canvas, r: RectF, p: Paint, color: Int, alpha: Int) {
        val sh = if (back == "gradient" || (back == "image" && image != null)) shader(r) else null
        p.color = if (sh != null) 0xFF000000.toInt() else if (back == "image") theme.tile else if (back == "solid") c1 else color
        p.shader = sh
        p.alpha = alpha.coerceIn(0, 255)
        c.drawRoundRect(r, radius, radius, p)
        p.shader = null
        p.alpha = 255
    }

    private fun shader(r: RectF): Shader {
        val w = r.width(); val h = r.height()
        val sh = made?.takeIf { madeW == w && madeH == h } ?: (if (back == "gradient") {
            val a = Math.toRadians(angle.toDouble())
            val x = sin(a).toFloat(); val y = -cos(a).toFloat()
            val half = (abs(x) * w + abs(y) * h) / 2
            LinearGradient(w / 2 - x * half, h / 2 - y * half, w / 2 + x * half, h / 2 + y * half, c1, c2, Shader.TileMode.CLAMP)
        } else BitmapShader(image!!, Shader.TileMode.CLAMP, Shader.TileMode.CLAMP)).also { made = it; madeW = w; madeH = h }
        place0.reset()
        if (back == "image") place0.setScale(w / image!!.width, h / image.height)
        place0.postTranslate(r.left, r.top)
        sh.setLocalMatrix(place0)
        return sh
    }

    companion object {
        /** Şu an çizilen kartın görünümü; karta özel ayar yoksa boş. */
        var now: CardLook? = null
            private set

        /** Kartın yazı büyütmesi. Yazısını kart boyuna göre seçen düzenler bununla çarpar, yoksa ayarın etkisi kalmaz. */
        val s: Float get() = now?.scale ?: 1f

        private val LIGHT = Typeface.create("sans-serif-light", Typeface.NORMAL)
        private val REGULAR = Typeface.create("sans-serif", Typeface.NORMAL)
        private val MEDIUM = Typeface.create("sans-serif-medium", Typeface.NORMAL)
        private val BOLD = Typeface.create("sans-serif", Typeface.BOLD)

        private fun face(normal: Typeface, thin: Typeface) = when (now?.weight) { "bold" -> BOLD; "thin" -> thin; else -> normal }
        val light: Typeface get() = face(LIGHT, LIGHT)
        val regular: Typeface get() = face(REGULAR, LIGHT)
        val medium: Typeface get() = face(MEDIUM, REGULAR)
        val bold: Typeface get() = face(BOLD, REGULAR)
    }
}
