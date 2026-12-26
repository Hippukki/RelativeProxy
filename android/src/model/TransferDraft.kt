// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

package app.relativeproxy

/**
 * Решения по переносу до окончательного подтверждения. Не обращается к хранилищу и сети.
 *
 * @property local Исходная ревизия телефона для проверки при окончательной записи.
 * @property incoming Проверенные данные одной передачи.
 * @property installed Установленные приложения, доступные для сопоставления.
 */
internal class TransferDraft(
    val local: ClientSettings,
    val incoming: TransferBundle,
    private val installed: Set<String>,
) {
    /** Настройки компьютера, уже отфильтрованные отправителем. */
    private val data = incoming.data

    /** Отдельное согласие на замену текущих правил. */
    var replaceRules = false

    /** Разрешение применить настройки новых лимитов, не заменяя существующие. */
    var useLimits = false

    /** Ссылки обновления, которые можно сохранить на телефоне. */
    val access = mutableSetOf<String>()

    /** Условный ключ для ссылки на невыбранный активный профиль. */
    private val emptyActive = newId()

    /** Серверы, которых нет в пакете, включая отсутствующий активный выбор. */
    val missing =
        incoming.missing.toMutableMap().apply {
            val usesActive = data.single || data.allGroups.any { it.target == "active" }
            val keepLocal = incoming.legacy && local.current != null
            if (incoming.rules && data.activeId == null && usesActive && !keepLocal)
                put(emptyActive, "Активный профиль компьютера")
        }

    /** Выбранные вручную замены непереданных подключений. */
    val replacements = mutableMapOf<String, String>()

    /** Условия, требующие выбора приложения или сохранения без активации. */
    val applications = incoming.applications(installed)

    /** Сопоставления по полному ключу условия, включая платформу. */
    val mapped = mutableMapOf<String, String>()

    init {
        val reserved =
            data.groups
                .flatMap { it.items }
                .filter { it.kind == "android" }
                .mapTo(mutableSetOf()) { it.name }
        for (app in applications.filter { it.kind == "windows" }) {
            val suggestion = suggestedPackage(app.name)
            if (suggestion != null && suggestion in installed && reserved.add(suggestion))
                mapped[app.key] = suggestion
        }
    }

    /** Не связывать пропущенные выходы автоматически с одноимёнными профилями телефона. */
    private fun mapMissing(identifiers: MutableMap<String, String>): Set<String> {
        val unresolved = missing.keys - replacements.keys
        for (id in missing.keys) {
            val replacement = replacements[id]
            if (replacement != null) require(local.connections.any { it.id == replacement })
            identifiers[id] = replacement ?: newId()
        }
        return unresolved
    }

    /** При RP1 сохранить прежний активный профиль телефона. RP2 содержит выбор компьютера. */
    private fun chooseActive(identifiers: Map<String, String>, unresolved: Set<String>): String? {
        if (incoming.legacy && local.current != null) return local.activeId
        val key = data.activeId ?: emptyActive
        val active = identifiers[key]?.takeUnless { key in unresolved }
        if (data.single && active == null)
            throw DisplayIssue(
                "Для одного подключения выберите замену активному профилю или откажитесь от переноса правил."
            )
        return active
    }

    /** Заменить только согласованные условия приложений. */
    private fun remapItem(item: RouteMember): RouteMember {
        val packageName = mapped[item.key] ?: return item
        require(item in applications && packageName in installed)
        return RouteMember("android", packageName)
    }

    /** Переназначить ссылки группы. Отсутствие профиля или резерва не разрешает чужой выход. */
    private fun remapGroup(
        group: RouteGroup,
        identifiers: Map<String, String>,
        unresolved: Set<String>,
        active: String?,
    ): RouteGroup {
        val unavailable =
            when (group.target) {
                "profile" -> group.ref in unresolved
                "pool" ->
                    data.pools.find { it.id == group.ref }?.members?.any { it in unresolved }
                        ?: true
                "active" -> active == null
                else -> false
            }
        val reference =
            if (group.target == "profile") identifiers.getValue(requireNotNull(group.ref))
            else group.ref
        return group.copy(
            items = group.items.map(::remapItem).distinctBy { it.key },
            ref = reference,
            backup = group.backup?.let { identifiers.getValue(it) },
            paused = group.paused || unavailable || group.backup in unresolved,
        )
    }

    /** Сохраняем пользовательские наборы телефона, не затронутые переносом. */
    private fun transferredCatalog(): String? {
        val incomingCatalog = ServiceCatalog.read(data.catalog)
        val keys = incomingCatalog.services.map { it.id }.toSet()
        val keep =
            ServiceCatalog.read(local.catalog).services.filter {
                it.source == null && it.id !in keys
            }
        return if (keep.isEmpty()) data.catalog
        else incomingCatalog.pack(incomingCatalog.services + keep)
    }

    /** Построить итог без записи. Отмена на любом этапе оставляет исходную ревизию неизменной. */
    fun preview(): ClientSettings {
        require(!replaceRules || incoming.rules)
        val profiles = TransferProfiles(local)
        val merged = profiles.merge(data, access, useLimits)
        val identifiers = profiles.identifiers
        if (!replaceRules) {
            val firstUse =
                local.connections.isEmpty() && local.groups.isEmpty() && local.activeId == null
            if (!firstUse) return merged
            return merged.copy(
                activeId = identifiers[data.activeId] ?: merged.connections.firstOrNull()?.id
            )
        }

        val unresolved = mapMissing(identifiers)
        val active = chooseActive(identifiers, unresolved)
        val pools =
            data.pools.map { pool ->
                pool.copy(
                    members = pool.members.map { identifiers.getValue(it) }.distinct(),
                    pin = pool.pin?.let { identifiers.getValue(it) },
                )
            }
        val next =
            merged.copy(
                activeId = active ?: local.activeId,
                single = data.single,
                pools = pools,
                groups = data.groups.map { remapGroup(it, identifiers, unresolved, active) },
                rest = remapGroup(data.rest, identifiers, unresolved, active),
                catalog = if (incoming.legacy) local.catalog else transferredCatalog(),
                previousCatalog = if (incoming.legacy) local.previousCatalog else local.catalog,
            )
        RuleIndex(next.allGroups, ServiceCatalog.read(next.catalog))
        return next
    }
}
