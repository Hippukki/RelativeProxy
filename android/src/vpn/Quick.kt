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
        if (
            Tunnel.state.running ||
                VpnService.prepare(this) == null &&
                    runCatching { Vault.load(this).let { it.current != null || it.managed } }
                        .getOrDefault(false)
        ) {
            Tunnel.toggle(this)
        } else {
            val intent = Intent(this, Main::class.java).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
            if (Build.VERSION.SDK_INT >= 34)
                startActivityAndCollapse(
                    PendingIntent.getActivity(this, 0, intent, PendingIntent.FLAG_IMMUTABLE)
                )
            else startActivityAndCollapse(intent)
        }
    }
}
