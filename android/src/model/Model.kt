package app.relativeproxy

import java.net.IDN
import java.net.InetAddress
import java.net.URI
import org.json.JSONArray
import org.json.JSONObject

internal fun obj(vararg pairs: Pair<String, Any>): JSONObject =
    JSONObject().apply { for ((key, value) in pairs) put(key, value) }

private fun JSONObject.str(key: String) = get(key) as String

private fun JSONObject.flag(key: String) = get(key) as Boolean

private fun <T> JSONArray.readItems(limit: Int, read: JSONObject.() -> T): List<T> {
    require(length() <= limit)
    return List(length()) { getJSONObject(it).read() }
}

private fun safe(text: String) =
    text.none { it.isISOControl() || it.category == CharCategory.FORMAT }

private val label = Regex("[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?")

fun domain(input: String, site: Boolean = true): String {
    var raw = input.trim()
    if (site && (raw.startsWith("https://", true) || raw.startsWith("http://", true))) {
        val uri = URI(raw)
        raw = uri.rawAuthority ?: error("Домен")
        require('@' !in raw)
        raw = raw.substringBefore(':')
    }
    if (site) raw = raw.removePrefix("*.").removeSuffix(".")
    require(safe(raw) && raw.length in 1..253)
    val d = IDN.toASCII(raw, IDN.USE_STD3_ASCII_RULES).lowercase()
    require(
        d.length <= 253 &&
            d.split('.').all(label::matches) &&
            d != "localhost" &&
            !d.endsWith(".localhost")
    )
    require(!site || ('.' in d && !d.substringAfterLast('.').all(Char::isDigit)))
    return d
}

fun legalIp(address: InetAddress): Boolean {
    val h = address.hostAddress.orEmpty().lowercase()
    val first = address.address.first().toInt() and 255
    return !(address.isAnyLocalAddress ||
        address.isLoopbackAddress ||
        address.isLinkLocalAddress ||
        address.isMulticastAddress ||
        address.address.size == 4 && (first == 0 || first >= 224) ||
        h.startsWith("172.30.217.") ||
        h.startsWith("fd8a:f279:64be:"))
}

fun server(input: String): String {
    val raw = input.trim().removeSurrounding("[", "]")
    if (':' in raw || raw.all { it in '0'..'9' || it == '.' }) {
        require(raw.isNotEmpty() && raw.matches(Regex("[a-fA-F0-9:.]{1,45}")))
        val ip = InetAddress.getByName(raw)
        require(legalIp(ip) && (':' in raw || ip.hostAddress == raw))
        return ip.hostAddress!!
    }
    return domain(raw, false)
}

data class Profile(
    val name: String,
    val scheme: String,
    val host: String,
    val port: Int,
    val username: String,
    val password: String,
) {
    companion object {
        const val NAME_LIMIT = 28
    }

    init {
        require(name.isNotBlank() && name.length <= NAME_LIMIT && safe(name))
        require(scheme == "https" || scheme == "http")
        require(host == server(host) && port in 1..65535)
        require(
            username.isNotBlank() &&
                username.length <= 256 &&
                ':' !in username &&
                username.none(Char::isISOControl)
        )
        require(password.length in 1..768 && password.none(Char::isISOControl))
    }

    fun json() =
        obj(
            "name" to name,
            "scheme" to scheme,
            "host" to host,
            "port" to port,
            "username" to username,
            "password" to password,
        )

    override fun toString() = name
}

data class Rule(val kind: String, val name: String, val proxy: Boolean) {
    // A domain and an Android package can have exactly the same name.
    internal val key = kind to name

    init {
        require(
            when (kind) {
                "domain" -> domain(name) == name
                "android" ->
                    name.matches(Regex("[a-zA-Z][a-zA-Z0-9_]*(\\.[a-zA-Z][a-zA-Z0-9_]*)+")) &&
                        name.length <= 255 &&
                        name != "app.relativeproxy"
                "windows" ->
                    name.length in 5..255 &&
                        safe(name) &&
                        name.endsWith(".exe", true) &&
                        '/' !in name &&
                        '\\' !in name
                else -> false
            }
        )
    }

    fun json() = obj("name" to name, "kind" to kind, "proxy" to proxy)
}

data class Rules(val defaultProxy: Boolean = true, val items: List<Rule> = emptyList()) {
    companion object {
        const val LIMIT = 128
    }

    init {
        require(items.size <= LIMIT && items.distinctBy { it.key }.size == items.size)
    }

    val unresolvedCount
        get() = items.count { it.kind == "windows" }

    val applications
        get() = items.filter { it.kind == "android" }

    fun json() = obj("defaultProxy" to defaultProxy, "items" to JSONArray(items.map { it.json() }))

    internal data class Change(val rules: Rules, val changesRoute: Boolean)

    internal fun change(rule: Rule, previous: Rule? = null): Change {
        val existing = items.firstOrNull { it.key == rule.key && it != previous }
        val remaining = items.filterNot { it == previous || it == existing }
        return Change(
            copy(items = remaining + rule),
            changesRoute = existing != null && existing.proxy != rule.proxy,
        )
    }
}

data class BundleV1(
    val profiles: List<Profile> = emptyList(),
    val rules: Rules? = null,
    val active: Int = 0,
) {
    init {
        require(
            profiles.size <= PROFILE_LIMIT &&
                profiles.distinctBy { it.name.lowercase() }.size == profiles.size
        )
        require(active == 0 || active in profiles.indices)
    }

    val activeProfile
        get() = profiles.getOrNull(active)

    // A missing plan in a transfer means "keep the phone's rules". Apply the default only in use.
    val effectiveRules = rules ?: Rules()

    fun json() =
        obj("version" to 1, "profiles" to JSONArray(profiles.map { it.json() }), "active" to active)
            .apply { rules?.let { put("rules", it.json()) } }

    fun nameTaken(name: String, except: Int) =
        profiles.indices.any { it != except && profiles[it].name.equals(name, true) }

    fun withProfile(index: Int, profile: Profile): BundleV1 {
        if (index < 0) return copy(profiles = profiles + profile, active = profiles.size)
        val updated = profiles.toMutableList()
        updated[index] = profile
        return copy(profiles = updated, active = index)
    }

    fun removeProfile(index: Int): BundleV1 {
        val nextActive =
            when {
                active > index -> active - 1
                active == index -> 0
                else -> active
            }
        return copy(
            profiles = profiles.filterIndexed { position, _ -> position != index },
            active = nextActive,
        )
    }

    fun merge(incoming: BundleV1): BundleV1 {
        val all = profiles.toMutableList()
        for (p in incoming.profiles) {
            if (p in all) continue
            var i = 2
            var name = p.name
            while (all.any { it.name.equals(name, true) }) {
                val suffix = " (" + (i++) + ")"
                name =
                    p.name.take(Profile.NAME_LIMIT - suffix.length).trimEnd {
                        it.isHighSurrogate()
                    } + suffix
            }
            all += p.copy(name = name)
        }
        return copy(profiles = all, rules = incoming.rules ?: rules)
    }

    companion object {
        const val PROFILE_LIMIT = 64

        fun read(text: String): BundleV1 {
            require(text.length <= 524288)
            val root = JSONObject(text)
            require(root.get("version") == 1)
            val profiles =
                root.getJSONArray("profiles").readItems(PROFILE_LIMIT) {
                    Profile(
                        str("name"),
                        str("scheme"),
                        server(str("host")),
                        get("port") as Int,
                        str("username"),
                        str("password"),
                    )
                }
            val rules =
                if (root.has("rules"))
                    with(root.getJSONObject("rules")) {
                        val items =
                            getJSONArray("items").readItems(Rules.LIMIT) {
                                Rule(str("kind"), str("name"), flag("proxy"))
                            }
                        Rules(flag("defaultProxy"), items)
                    }
                else null
            return BundleV1(profiles, rules, root.optInt("active", 0))
        }
    }
}

private val knownApps =
    mapOf(
        "chrome.exe" to "com.android.chrome",
        "telegram.exe" to "org.telegram.messenger",
        "discord.exe" to "com.discord",
        "msedge.exe" to "com.microsoft.emmx",
        "firefox.exe" to "org.mozilla.firefox",
        "brave.exe" to "com.brave.browser",
        "whatsapp.exe" to "com.whatsapp",
        "spotify.exe" to "com.spotify.music",
        "opera.exe" to "com.opera.browser",
        "zoom.exe" to "us.zoom.videomeetings",
        "steam.exe" to "com.valvesoftware.android.steam.community",
        "signal.exe" to "org.thoughtcrime.securesms",
        "slack.exe" to "com.Slack",
        "teams.exe" to "com.microsoft.teams",
    )

fun Rules.mapped(installed: Set<String>): Rules {
    val used = applications.mapTo(mutableSetOf()) { it.name }
    return copy(
        items =
            items.map { r ->
                if (r.kind != "windows") return@map r
                val pkg = knownApps[r.name.lowercase()]
                if (pkg != null && pkg in installed && used.add(pkg)) Rule("android", pkg, r.proxy)
                else r
            }
    )
}
