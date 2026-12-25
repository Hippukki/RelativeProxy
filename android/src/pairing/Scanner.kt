// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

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

/** Экран сканирования приглашения RP1. */
class Scanner : Activity(), SurfaceHolder.Callback {
    /** Открытая задняя камера. */
    private var camera: Camera? = null

    /** Поверхность предварительного просмотра. */
    private lateinit var preview: SurfaceView

    /** Последовательный исполнитель распознавания кадров. */
    private val worker = Executors.newSingleThreadExecutor()

    /** Защита от одновременной обработки нескольких кадров. */
    private val reading = AtomicBoolean(false)

    /** Признак видимого экрана. */
    private var active = false

    /**
     * Создать защищённый экран сканирования.
     *
     * @param state Сохранённое состояние экрана.
     */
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

    /** Возобновить захват изображения. */
    override fun onResume() {
        super.onResume()
        active = true
        open()
    }

    /** Приостановить чтение и освободить камеру. */
    override fun onPause() {
        active = false
        release()
        super.onPause()
    }

    /** Завершить фоновое распознавание. */
    override fun onDestroy() {
        worker.shutdownNow()
        super.onDestroy()
    }

    /**
     * Открыть камеру при готовности поверхности.
     *
     * @param holder Поверхность просмотра.
     */
    override fun surfaceCreated(holder: SurfaceHolder) = open()

    /**
     * Сохранить настройки предпросмотра при изменении поверхности.
     *
     * @param holder Поверхность просмотра.
     * @param fmt Формат пикселей.
     * @param width Ширина.
     * @param height Высота.
     */
    override fun surfaceChanged(holder: SurfaceHolder, fmt: Int, width: Int, height: Int) = Unit

    /**
     * Освободить камеру при уничтожении поверхности.
     *
     * @param holder Удаляемая поверхность.
     */
    override fun surfaceDestroyed(holder: SurfaceHolder) = release()

    /** Снять обработчик кадров и закрыть камеру. */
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

    /** Подготовить камеру и вписать изображение в область просмотра. */
    private fun open() {
        if (!active || camera != null || !preview.holder.surface.isValid) return
        try {
            val info = Camera.CameraInfo()
            val id =
                (0 until Camera.getNumberOfCameras()).first {
                    Camera.getCameraInfo(it, info)
                    info.facing == Camera.CameraInfo.CAMERA_FACING_BACK
                }
            val openedCamera = Camera.open(id)
            camera = openedCamera
            val degrees =
                (info.orientation + 360 - windowManager.defaultDisplay.rotation * 90) % 360
            openedCamera.setDisplayOrientation(degrees)
            val param = openedCamera.parameters
            val size =
                param.supportedPreviewSizes.minBy { abs(it.width - 1280) + abs(it.height - 720) }
            param.setPreviewSize(size.width, size.height)
            param.previewFormat = ImageFormat.NV21
            if (Camera.Parameters.FOCUS_MODE_CONTINUOUS_PICTURE in param.supportedFocusModes)
                param.focusMode = Camera.Parameters.FOCUS_MODE_CONTINUOUS_PICTURE
            openedCamera.parameters = param
            val frame = preview.parent as FrameLayout
            frame.post {
                val aspect =
                    if (degrees % 180 == 0) size.width.toFloat() / size.height
                    else size.height.toFloat() / size.width
                val width = minOf(frame.width, (frame.height * aspect).toInt())
                preview.layoutParams =
                    FrameLayout.LayoutParams(width, (width / aspect).toInt(), Gravity.CENTER)
            }
            openedCamera.setPreviewDisplay(preview.holder)
            openedCamera.setPreviewCallback { buffer, _ -> scanFrame(buffer, size) }
            openedCamera.startPreview()
        } catch (error: Exception) {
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

    /**
     * Распознать очередной кадр в фоне и вернуть приглашение.
     *
     * @param buffer Данные кадра NV21.
     * @param size Размер кадра.
     */
    private fun scanFrame(buffer: ByteArray?, size: Camera.Size) {
        if (buffer == null || worker.isShutdown || !reading.compareAndSet(false, true)) return
        worker.execute {
            val text = runCatching { decode(buffer, size) }.getOrNull()
            if (
                text == null ||
                    (!text.startsWith("RP1|") && !text.startsWith("RP2|")) ||
                    text.length > 128
            ) {
                reading.set(false)
                return@execute
            }
            runOnUiThread {
                if (active && !isFinishing) {
                    setResult(RESULT_OK, Intent().putExtra("qr", text))
                    finish()
                }
            }
        }
    }

    /**
     * Прочитать QR-код по яркостному каналу.
     *
     * @param buffer Данные кадра.
     * @param size Размер изображения.
     * @return Текст распознанного кода.
     */
    private fun decode(buffer: ByteArray, size: Camera.Size): String {
        val source =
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
        return QRCodeReader().decode(BinaryBitmap(HybridBinarizer(source))).text
    }
}
