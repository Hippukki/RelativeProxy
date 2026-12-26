// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import android.app.Activity
import android.content.Intent
import android.net.VpnService
import android.os.Bundle
import android.util.Log

/** Отдельный вход тестового APK. В основной манифест и сборку не включается. */
class EngineTest : Activity() {
    /** Запросить системное разрешение эмулятора и начать проверку. */
    override fun onCreate(state: Bundle?) {
        super.onCreate(state)
        if (intent.getBooleanExtra("review", false)) {
            TransferReview().open(this)
            return
        }
        val permission = VpnService.prepare(this)
        if (permission == null) runTest() else startActivityForResult(permission, 1)
    }

    /** После подтверждения запустить тестовую службу. */
    override fun onActivityResult(requestCode: Int, resultCode: Int, data: Intent?) {
        if (resultCode == RESULT_OK) runTest() else Log.e("RPCheck", "VPN permission denied")
    }

    /** Передать тестовой службе публичные параметры стенда. */
    private fun runTest() {
        startService(
            Intent(this, TestVpn::class.java)
                .putExtra("local", intent.getStringExtra("local"))
                .putExtra("probe", intent.getBooleanExtra("probe", false))
        )
    }
}
