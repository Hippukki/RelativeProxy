package app.relativeproxy

import android.app.AlertDialog
import kotlin.concurrent.thread

internal class ImportCoordinator(private val activity: Main) {
    private var pending: PairClient? = null

    fun cancel() {
        pending?.close()
        pending = null
    }

    fun receive(qr: String) {
        val client = PairClient()
        pending = client
        val dialog =
            activity.secureDialog(
                AlertDialog.Builder(activity)
                    .setTitle("Связь с Desktop")
                    .setMessage("Проверяем QR-код и связь с ПК…")
                    .setNegativeButton("Отмена") { _, _ -> cancel() }
                    .setOnCancelListener { cancel() }
            )

        thread {
            val payload =
                runCatching {
                        client.use { it.receive(qr) { code -> displayCode(client, dialog, code) } }
                    }
                    .getOrNull()

            activity.runOnUiThread {
                if (pending !== client || activity.isDestroyed) return@runOnUiThread
                pending = null
                dialog.dismiss()
                if (payload == null) journal.warning("ImportFailed")
                if (payload == null)
                    activity.info(
                        "Передача прервана",
                        "Проверьте время на обоих устройствах и подключение к одной сети. Убедитесь, что Desktop доступен в частной сети, и создайте новый QR-код.",
                    )
                else review(payload)
            }
        }
    }

    private fun displayCode(client: PairClient, dialog: AlertDialog, code: String) {
        activity.runOnUiThread {
            if (pending !== client || activity.isDestroyed) return@runOnUiThread
            dialog.setTitle("Код   " + code.chunked(3).joinToString("  "))
            dialog.setMessage(
                "Сверьте код на экранах телефона и ПК. Подтвердите передачу на ПК, только если все шесть цифр совпадают."
            )
        }
    }

    private fun review(incoming: BundleV1) =
        with(activity) {
            val adjusted = incoming.copy(rules = incoming.rules?.mapped(installed.keys))
            val merged =
                try {
                    data.merge(adjusted)
                } catch (e: Exception) {
                    journal.warning("ImportRejected")
                    say("После импорта будет превышен лимит в 64 профиля.")
                    return
                }
            val lines =
                mutableListOf("Новых профилей  ·  " + (merged.profiles.size - data.profiles.size))
            for (profile in merged.profiles.drop(data.profiles.size)) lines +=
                profile.name +
                    "  ·  " +
                    profile.scheme.uppercase() +
                    "  " +
                    profile.host +
                    ":" +
                    profile.port
            adjusted.rules?.let { rules ->
                lines += "\nТекущие правила будут заменены."
                lines += "По умолчанию " + if (rules.defaultProxy) "через прокси" else "напрямую"
                for (rule in rules.items) lines +=
                    (if (rule.proxy) "Прокси  ·  " else "Прямо  ·  ") +
                        (installed[rule.name] ?: rule.name) +
                        if (rule.kind == "windows") "  (неактивно)" else ""
                if (rules.items.any { it.kind == "windows" })
                    lines += "\nДля неактивных правил выберите приложение в «Маршрутах»."
            }
            confirm("Импорт с ПК", lines.joinToString("\n"), "Сохранить") {
                if (save(merged)) {
                    navigate(HOME_PAGE)
                    journal.info("ImportComplete")
                    say("Импорт завершён.")
                }
            }
        }
}
