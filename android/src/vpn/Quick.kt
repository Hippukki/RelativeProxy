// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.content.Intent
import android.net.VpnService
import android.service.quicksettings.Tile
import android.service.quicksettings.TileService
import androidx.core.service.quicksettings.PendingIntentActivityWrapper
import androidx.core.service.quicksettings.TileServiceCompat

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
        val revision = if (!running && VpnService.prepare(this) == null) quickRevision() else null
        if (revision != null) {
            Tunnel.start(this, revision)
        } else {
            val intent = Intent(this, Main::class.java).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
            if (running) intent.action = Tunnel.REVIEW_STOP
            TileServiceCompat.startActivityAndCollapse(
                this,
                PendingIntentActivityWrapper(this, 0, intent, 0, false),
            )
        }
    }

    /** Для незащищённого входа и системных исключений показывать предупреждение приложения. */
    private fun quickRevision() = runCatching {
        val settings = Vault.load(this)
        val plan = SessionPlan(settings)
        val ready =
            settings.excludedApps.isEmpty() &&
                plan.servers.values.none { it.scheme == "http" } &&
                plan.routes.none { it.servers.isEmpty() && !it.allowDirect } &&
                (settings.current != null || settings.managed) &&
                (!settings.single || settings.current != null)
        settings.revision.takeIf { ready }
    }
        .getOrNull()
}
