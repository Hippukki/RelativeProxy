// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.app.PendingIntent
import android.content.Intent
import android.net.VpnService
import android.os.Build
import android.service.quicksettings.Tile
import android.service.quicksettings.TileService

/** Плитка быстрых настроек для управления VPN. */
class Quick : TileService() {
    /** Синхронизировать плитку с состоянием службы. */
    override fun onStartListening() {
        val status = Tunnel.state
        qsTile?.apply {
            label = "Relative Proxy"
            subtitle = status.title
            state = if (status.running) Tile.STATE_ACTIVE else Tile.STATE_INACTIVE
            updateTile()
        }
    }

    /** Дождаться разблокировки устройства и обработать нажатие. */
    override fun onClick() {
        if (isLocked) {
            unlockAndRun { tap() }
        } else tap()
    }

    /** Переключить VPN или открыть настройку подключения. */
    private fun tap() {
        val running = Tunnel.state.running
        if (!running && VpnService.prepare(this) == null && canConnect()) {
            Tunnel.start(this)
        } else {
            val intent = Intent(this, Main::class.java).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
            if (running) intent.action = Tunnel.REVIEW_STOP
            if (Build.VERSION.SDK_INT >= 34)
                startActivityAndCollapse(
                    PendingIntent.getActivity(this, 0, intent, PendingIntent.FLAG_IMMUTABLE)
                )
            else startActivityAndCollapse(intent)
        }
    }

    /** Для незащищённого входа и системных исключений показывать предупреждение приложения. */
    private fun canConnect() =
        runCatching {
                val settings = Vault.load(this)
                val plan = SessionPlan(settings)
                settings.excludedApps.isEmpty() &&
                    plan.servers.values.none { it.scheme == "http" } &&
                    plan.routes.none { it.servers.isEmpty() && !it.allowDirect } &&
                    (settings.current != null || settings.managed) &&
                    (!settings.single || settings.current != null)
            }
            .getOrDefault(false)
}
