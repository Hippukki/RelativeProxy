@file:Suppress("DEPRECATION")

package app.relativeproxy

import android.app.Activity
import android.content.Intent
import android.graphics.ImageFormat
import android.hardware.Camera
import android.os.Bundle
import android.view.*
import android.widget.*
import com.google.zxing.BinaryBitmap
import com.google.zxing.PlanarYUVLuminanceSource
import com.google.zxing.common.HybridBinarizer
import com.google.zxing.qrcode.QRCodeReader
import java.util.concurrent.Executors
import java.util.concurrent.atomic.AtomicBoolean
import kotlin.math.abs

class Scanner : Activity(), SurfaceHolder.Callback {
    private var camera: Camera? = null
    private lateinit var preview: SurfaceView
    private val worker = Executors.newSingleThreadExecutor()
    private val reading = AtomicBoolean(false)
    private var active = false

    override fun onCreate(state: Bundle?) {
        super.onCreate(state)
        window.addFlags(WindowManager.LayoutParams.FLAG_SECURE)
        val root = column()
        insets(root)
        root.add(
            label("Сканировать QR", 22, Text, true).apply { gravity = Gravity.CENTER },
            top = 18,
        )
        root.add(
            label(
                    "В Desktop откройте «Профили прокси» → «Связать устройство». QR-код должен целиком попасть в кадр.",
                    15,
                )
                .apply {
                    setPadding(dp(20), dp(10), dp(20), dp(17))
                    gravity = Gravity.CENTER
                }
        )
        val frame = root.add(FrameLayout(this), Full, 0, weight = 1f)
        preview = SurfaceView(this)
        preview.holder.addCallback(this)
        frame.addView(preview, FrameLayout.LayoutParams(Full, Full, Gravity.CENTER))
        root.add(button("Отмена") { finish() }, top = 12)
        setContentView(root)
    }

    override fun onResume() {
        super.onResume()
        active = true
        open()
    }

    override fun onPause() {
        active = false
        release()
        super.onPause()
    }

    override fun onDestroy() {
        worker.shutdownNow()
        super.onDestroy()
    }

    override fun surfaceCreated(holder: SurfaceHolder) = open()

    override fun surfaceChanged(holder: SurfaceHolder, fmt: Int, w: Int, h: Int) = Unit

    override fun surfaceDestroyed(holder: SurfaceHolder) = release()

    private fun release() {
        camera?.run {
            runCatching {
                setPreviewCallback(null)
                stopPreview()
            }
            release()
        }
        camera = null
    }

    private fun open() {
        if (!active || camera != null || !preview.holder.surface.isValid) return
        try {
            val info = Camera.CameraInfo()
            val id =
                (0 until Camera.getNumberOfCameras()).first {
                    Camera.getCameraInfo(it, info)
                    info.facing == Camera.CameraInfo.CAMERA_FACING_BACK
                }
            val c = Camera.open(id)
            camera = c
            val degrees =
                (info.orientation + 360 - windowManager.defaultDisplay.rotation * 90) % 360
            c.setDisplayOrientation(degrees)
            val param = c.parameters
            val size =
                param.supportedPreviewSizes.minBy { abs(it.width - 1280) + abs(it.height - 720) }
            param.setPreviewSize(size.width, size.height)
            param.previewFormat = ImageFormat.NV21
            if (Camera.Parameters.FOCUS_MODE_CONTINUOUS_PICTURE in param.supportedFocusModes)
                param.focusMode = Camera.Parameters.FOCUS_MODE_CONTINUOUS_PICTURE
            c.parameters = param
            val frame = preview.parent as FrameLayout
            frame.post {
                val aspect =
                    if (degrees % 180 == 0) size.width.toFloat() / size.height
                    else size.height.toFloat() / size.width
                val width = minOf(frame.width, (frame.height * aspect).toInt())
                preview.layoutParams =
                    FrameLayout.LayoutParams(width, (width / aspect).toInt(), Gravity.CENTER)
            }
            c.setPreviewDisplay(preview.holder)
            c.setPreviewCallback { buffer, _ ->
                if (buffer != null && reading.compareAndSet(false, true) && !worker.isShutdown)
                    worker.execute {
                        val text =
                            runCatching {
                                    val src =
                                        PlanarYUVLuminanceSource(
                                            buffer,
                                            size.width,
                                            size.height,
                                            0,
                                            0,
                                            size.width,
                                            size.height,
                                            false,
                                        )
                                    QRCodeReader().decode(BinaryBitmap(HybridBinarizer(src))).text
                                }
                                .getOrNull()
                        if (text != null && text.startsWith("RP1|") && text.length <= 128)
                            runOnUiThread {
                                if (active && !isFinishing) {
                                    setResult(RESULT_OK, Intent().putExtra("qr", text))
                                    finish()
                                }
                            }
                        else reading.set(false)
                    }
            }
            c.startPreview()
        } catch (e: Exception) {
            release()
            Toast.makeText(
                    this,
                    "Не удалось открыть камеру. Проверьте разрешение.",
                    Toast.LENGTH_LONG,
                )
                .show()
            finish()
        }
    }
}
