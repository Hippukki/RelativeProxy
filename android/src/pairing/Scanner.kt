// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

@file:Suppress("DEPRECATION")

package app.relativeproxy

import android.content.Intent
import android.graphics.ImageFormat
import android.hardware.Camera
import android.os.Bundle
import android.view.*
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import androidx.compose.ui.viewinterop.AndroidView
import com.google.zxing.BinaryBitmap
import com.google.zxing.PlanarYUVLuminanceSource
import com.google.zxing.common.HybridBinarizer
import com.google.zxing.qrcode.QRCodeReader
import java.util.concurrent.Executors
import java.util.concurrent.atomic.AtomicBoolean
import kotlin.math.abs

/** Экран сканирования приглашений RP1 и RP2. */
class Scanner : ComponentActivity(), SurfaceHolder.Callback {
    /** Открытая задняя камера. */
    private var camera: Camera? = null

    /** Поверхность предварительного просмотра. */
    private lateinit var preview: SurfaceView
    private var aspect by mutableFloatStateOf(.75f)

    /** Последовательный исполнитель распознавания кадров. */
    private val worker = Executors.newSingleThreadExecutor()

    /** Защита от одновременной обработки нескольких кадров. */
    private val reading = AtomicBoolean(false)

    /** Признак видимого экрана. */
    private var active = false

    /** После ошибки не открывать камеру снова при каждом возврате или повороте экрана. */
    private var cameraFailed by mutableStateOf(false)

    /**
     * Создать защищённый экран сканирования.
     *
     * @param savedInstanceState Сохранённое состояние экрана.
     */
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        cameraFailed = savedInstanceState?.getBoolean("cameraFailed") == true
        window.addFlags(WindowManager.LayoutParams.FLAG_SECURE)
        enableEdgeToEdge()
        setContent {
            RelativeTheme {
                Column(
                    Modifier.fillMaxSize().background(Ink).safeDrawingPadding().padding(18.dp),
                    verticalArrangement = Arrangement.spacedBy(14.dp),
                ) {
                    Title("Сканировать QR", size = 22)
                    if (cameraFailed) {
                        Column(
                            Modifier.weight(1f).fillMaxWidth().verticalScroll(rememberScrollState()),
                            verticalArrangement = Arrangement.spacedBy(12.dp),
                        ) {
                            Notice("Не удалось открыть камеру.", Amber)
                            Caption(
                                "Проверьте разрешение на использование камеры и закройте другие приложения, которые её используют.",
                                tone = Fore,
                                size = 14,
                            )
                            Action("Повторить", Modifier.fillMaxWidth(), primary = true) {
                                // Новый SurfaceView откроет камеру только после создания поверхности.
                                cameraFailed = false
                            }
                        }
                    } else {
                        Caption(
                            "На ПК откройте «Перенос по QR». QR-код должен целиком попасть в кадр."
                        )
                        Box(Modifier.weight(1f).fillMaxWidth(), contentAlignment = Alignment.Center) {
                            AndroidView(
                                factory = { context ->
                                    SurfaceView(context).also {
                                        preview = it
                                        it.holder.addCallback(this@Scanner)
                                    }
                                },
                                modifier = Modifier.aspectRatio(aspect),
                            )
                        }
                    }
                    Action(if (cameraFailed) "Закрыть" else "Отмена", Modifier.fillMaxWidth()) {
                        finish()
                    }
                }
            }
        }
    }

    /** Сохранить только признак ошибки камеры, без кадров или данных приглашения. */
    override fun onSaveInstanceState(outState: Bundle) {
        outState.putBoolean("cameraFailed", cameraFailed)
        super.onSaveInstanceState(outState)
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
    override fun surfaceCreated(holder: SurfaceHolder) {
        if (holder === preview.holder) open()
    }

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
    override fun surfaceDestroyed(holder: SurfaceHolder) {
        if (holder === preview.holder) release()
    }

    /** Снять обработчик кадров и закрыть камеру. */
    private fun release() {
        val previous = camera ?: return
        camera = null
        runCatching {
            previous.setPreviewCallback(null)
            previous.stopPreview()
        }
        runCatching { previous.release() }
    }

    /** Подготовить камеру и вписать изображение в область просмотра. */
    private fun open() {
        if (
            !active || cameraFailed || camera != null ||
                !::preview.isInitialized || !preview.holder.surface.isValid
        )
            return
        try {
            val info = Camera.CameraInfo()
            val id =
                (0 until Camera.getNumberOfCameras()).first {
                    Camera.getCameraInfo(it, info)
                    info.facing == Camera.CameraInfo.CAMERA_FACING_BACK
                }
            val openedCamera = Camera.open(id)
            camera = openedCamera
            openedCamera.setErrorCallback { _, failed ->
                if (camera === failed) {
                    cameraFailed = true
                    release()
                }
            }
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
            aspect =
                if (degrees % 180 == 0) size.width.toFloat() / size.height
                else size.height.toFloat() / size.width
            openedCamera.setPreviewDisplay(preview.holder)
            openedCamera.setPreviewCallback { buffer, _ -> scanFrame(buffer, size) }
            openedCamera.startPreview()
        } catch (_: Exception) {
            cameraFailed = true
            release()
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
