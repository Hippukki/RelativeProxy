// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

import org.json.JSONObject

/**
 * Полученный набор до решения пользователя. Импорт работает только с копиями.
 *
 * @property data Проверенные настройки и выбранные подключения на компьютере.
 * @property rules Разрешён ли перенос правил отправителем.
 * @property missing Непереданные назначения с подписями для ручной замены.
 * @property legacy Перенос со старого клиента, который не передаёт активный выбор.
 */
internal class TransferBundle
private constructor(
    val data: ClientSettings,
    val rules: Boolean,
    val missing: Map<String, String>,
    val legacy: Boolean,
) {
    /** Собрать все сопоставляемые условия без повторов в разных группах. */
    fun applications(installed: Set<String>) =
        data.groups
            .flatMap { it.items }
            .filter { it.kind == "windows" || it.kind == "android" && it.name !in installed }
            .distinctBy { it.key }

    companion object {
        /** Преобразовать старый пакет, сохраняя различие между пустыми и невыбранными правилами. */
        fun compatible(bundle: BundleV1): TransferBundle {
            require(bundle.profiles.isNotEmpty() || bundle.rules != null)
            return TransferBundle(
                ClientSettings.migrate(bundle),
                bundle.rules != null,
                emptyMap(),
                true,
            )
        }

        /** Проверить формат и все зависимости RP2 до подтверждения доставки компьютеру. */
        fun read(text: String): TransferBundle {
            require(text.length in 1..524288)
            val root = JSONObject(text)
            require(root.get("version") == 2)
            val rules = root.flag("rules")
            val data = ClientSettings.read(root.getJSONObject("settings"))
            require(data.excludedApps.isEmpty() && data.subscriptions.none { it.auto })
            require(data.connections.isNotEmpty() || rules)
            val sent = data.connections.associateBy { it.id }
            require(data.limits.all { sent[it.profile]?.server?.isProxy == true })
            require(
                data.subscriptions.all { source -> data.connections.any { it.source == source.id } }
            )
            val missing =
                root.getJSONArray("missing").readItems(ClientSettings.MAX_CONNECTIONS) {
                    val id = str("id")
                    val name = str("name")
                    checkId(id)
                    checkLabel(name, 128)
                    id to name
                }
            require(missing.size == missing.distinctBy { it.first }.size)
            val required = data.pools.flatMapTo(mutableSetOf()) { it.members }
            if (rules) {
                for (g in data.allGroups) {
                    if (g.target == "profile") required += requireNotNull(g.ref)
                    if (g.failure == "backup") required += requireNotNull(g.backup)
                }
                if (data.single || data.allGroups.any { it.target == "active" })
                    data.activeId?.let { required += it }
                RuleIndex(data.allGroups, ServiceCatalog.read(data.catalog))
            } else
                require(
                    data.groups.isEmpty() &&
                        data.pools.isEmpty() &&
                        !data.single &&
                        data.catalog == null
                )
            require(missing.map { it.first }.toSet() == required - sent.keys)
            require(data.activeId == null || data.activeId in sent || data.activeId in required)
            return TransferBundle(data, rules, missing.toMap(), false)
        }
    }
}
