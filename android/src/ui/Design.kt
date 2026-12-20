package app.relativeproxy

import android.app.Activity
import android.app.AlertDialog
import android.content.Context
import android.content.res.ColorStateList
import android.graphics.*
import android.graphics.drawable.*
import android.os.Build
import android.view.*
import android.widget.*
import kotlin.math.*

const val Ink = 0xff0c121e.toInt()
const val Panel = 0xff151f2f.toInt()
const val Border = 0xff29384c.toInt()
const val Mint = 0xff40eec5.toInt()
const val Text = 0xfff4f8ff.toInt()
const val Soft = 0xffb2c2d7.toInt()
const val Hint = 0xff93a7c0.toInt()
const val Rose = 0xffff98a7.toInt()
const val Deep = 0xff052c2c.toInt()
const val Selected = 0xff153e3d.toInt()
const val Full = -1
const val Auto = -2

fun Context.dp(n: Int) = (n * resources.displayMetrics.density).roundToInt()

fun Context.shape(c: Int = Panel, radius: Int = 16, stroke: Int = Border) =
    GradientDrawable().apply {
        cornerRadius = dp(radius).toFloat()
        setColor(c)
        if (stroke != 0) setStroke(dp(1), stroke)
    }

fun Context.column() = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }

fun Context.row() = LinearLayout(this).apply { gravity = Gravity.CENTER_VERTICAL }

fun <T : View> LinearLayout.add(
    v: T,
    w: Int = Full,
    h: Int = Auto,
    top: Int = 0,
    left: Int = 0,
    weight: Float = 0f,
): T {
    addView(
        v,
        LinearLayout.LayoutParams(w, h, weight).apply {
            topMargin = context.dp(top)
            leftMargin = context.dp(left)
        },
    )
    return v
}

fun Context.label(value: String, size: Int = 14, c: Int = Soft, strong: Boolean = false) =
    TextView(this).apply {
        text = value
        textSize = size.toFloat()
        setTextColor(c)
        setLineSpacing(dp(2).toFloat(), 1f)
        if (strong) typeface = Typeface.create("sans-serif-medium", Typeface.NORMAL)
    }

fun Context.pressable(v: View, fill: Int, outline: Int, action: () -> Unit) {
    v.background =
        RippleDrawable(ColorStateList.valueOf(0x3340eec5), shape(fill, 14, outline), null)
    v.isClickable = true
    v.isFocusable = true
    v.setOnClickListener { action() }
}

fun Context.button(
    title: String,
    primary: Boolean = false,
    color: Int = if (primary) Deep else Text,
    click: () -> Unit,
): TextView {
    val v = label(title, if (primary) 17 else 15, color, true)
    v.gravity = Gravity.CENTER
    v.minHeight = dp(if (primary) 55 else 48)
    v.setPadding(dp(10), dp(10), dp(10), dp(10))
    pressable(v, if (primary) Mint else Panel, if (primary) 0 else Border, click)
    v.accessibilityDelegate =
        object : View.AccessibilityDelegate() {
            override fun onInitializeAccessibilityNodeInfo(
                host: View,
                info: android.view.accessibility.AccessibilityNodeInfo,
            ) {
                super.onInitializeAccessibilityNodeInfo(host, info)
                info.className = "android.widget.Button"
            }
        }
    return v
}

fun Activity.secureDialog(builder: AlertDialog.Builder): AlertDialog {
    val d = builder.create()
    d.window?.apply {
        addFlags(WindowManager.LayoutParams.FLAG_SECURE)
        setBackgroundDrawable(shape(Panel, 22, Border))
    }
    d.show()
    return d
}

fun Activity.insets(view: View) {
    if (Build.VERSION.SDK_INT >= 30) {
        window.setDecorFitsSystemWindows(false)
        view.setOnApplyWindowInsetsListener { v, i ->
            val edges =
                i.getInsets(
                    WindowInsets.Type.systemBars() or
                        WindowInsets.Type.displayCutout() or
                        WindowInsets.Type.ime()
                )
            v.setPadding(edges.left, edges.top, edges.right, edges.bottom)
            i
        }
    }
}

class Orbit(c: Context) : View(c) {
    private val p = Paint(Paint.ANTI_ALIAS_FLAG)

    override fun onDraw(canvas: Canvas) {
        val w = width.toFloat()
        val h = height.toFloat()
        val u = minOf(h / 148f, w / 247f)
        if (u <= 0) return
        val clip = Path()
        clip.addRoundRect(0f, 0f, w, h, 20 * u, 20 * u, Path.Direction.CW)
        canvas.clipPath(clip)
        p.shader =
            LinearGradient(
                0f,
                0f,
                w,
                h,
                0xff192838.toInt(),
                0xff0f4048.toInt(),
                Shader.TileMode.CLAMP,
            )
        canvas.drawRect(0f, 0f, w, h, p)
        canvas.translate(w - 50 * u, h + 3 * u)
        canvas.scale(u, u)
        p.shader = RadialGradient(0f, -52f, 119f, 0x443fecc8, 0x0040eec5, Shader.TileMode.CLAMP)
        canvas.drawCircle(0f, -52f, 119f, p)
        p.shader = null
        p.color = 0x664fe7cf
        for (lat in -84..84 step 3) {
            val a = Math.toRadians(lat.toDouble())
            for (lon in -88..88 step 4) {
                val b = Math.toRadians(lon.toDouble())
                val x = (102 * cos(a) * sin(b)).toFloat()
                val y = (102 * sin(a)).toFloat()
                if (sin(a * 7 + b * 4) + sin(b * 5 - a * 2) + cos(b * 8 + a * 3) < -.8) continue
                canvas.drawCircle(
                    .93f * x + .37f * y,
                    -.37f * x + .93f * y,
                    if (x < -68) 0.6f else 1.04f,
                    p,
                )
            }
        }
        p.style = Paint.Style.STROKE
        p.strokeWidth = 1f
        p.color = 0x5548e8d2
        canvas.drawCircle(0f, 0f, 102f, p)
        for (i in 0..2) {
            val path = Path()
            path.moveTo(-124f, -25f - 25 * i)
            path.cubicTo(-70f, -126f - 15 * i, -15f, -96f + 40 * i, 67f, -34f - 44 * i)
            p.color = if (i == 1) 0x9945f5d2.toInt() else 0x5545dfcf
            canvas.drawPath(path, p)
            val m = PathMeasure(path, false)
            val xy = FloatArray(2)
            m.getPosTan(m.length * (.22f + .24f * i), xy, null)
            p.style = Paint.Style.FILL
            p.shader =
                RadialGradient(
                    xy[0],
                    xy[1],
                    13f,
                    0xa03fedcd.toInt(),
                    0x003fedcd,
                    Shader.TileMode.CLAMP,
                )
            p.color = Color.WHITE
            canvas.drawCircle(xy[0], xy[1], 13f, p)
            p.shader = null
            canvas.drawCircle(xy[0], xy[1], 2.35f, p)
            p.style = Paint.Style.STROKE
        }
        p.style = Paint.Style.FILL
    }
}
