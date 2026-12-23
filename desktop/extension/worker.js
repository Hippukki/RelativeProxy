"use strict";

// The native bridge only supplies region snapshots. Standalone control is separate.
const ids = ["region-position", "region-page"];
const ruleId = 1201;
const maxDomains = 128;
const allRuleIds = Array.from({ length: maxDomains + 1 }, (_, i) => ruleId + i);
const scriptId = (id, i) => (i ? id + "-" + i : id);
const allIds = allRuleIds.flatMap((_, i) => ids.map((id) => scriptId(id, i)));
const host = "com.relativeproxy.region";
const retryName = "relative-region-reconnect";
let port,
  watchdog,
  selected,
  active,
  status = "starting";
let pagesPatched = false;
let generation = 0,
  queue = Promise.resolve();

// Proxy hostnames can have a single label. Site rules must be DNS suffixes.
function validDnsName(name, site) {
  if (name.length > 253) return false;
  const labels = name.split(".");
  if (site && (labels.length < 2 || /^\d+$/.test(labels.at(-1)))) return false;
  return labels.every((label) => /^[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?$/.test(label));
}

// Only the desktop wire format uses a sign in front of each domain.
function desktopScope({ state, defaultProxy, domains }) {
  if (state !== "scoped") return null;
  if (!Array.isArray(domains) || domains.length > maxDomains) throw Error("Scope");
  return {
    defaultProxy,
    domains: domains.map((value) => {
      if (typeof value !== "string" || !/^[+-]/.test(value)) throw Error("Policy");
      return { name: value.slice(1), proxy: value[0] === "+" };
    }),
  };
}

// Each included domain gets its own exclusions. A narrower proxy rule can
// re-enable a subtree inside a direct exception. No URL history is collected.
function scopeFor({ defaultProxy, domains }) {
  if (typeof defaultProxy !== "boolean" || !domains.length || domains.length > maxDomains)
    throw Error("Scope");
  const names = new Set();
  for (const { name, proxy } of domains) {
    if (typeof name !== "string" || typeof proxy !== "boolean") throw Error("Policy");
    if (names.has(name) || !validDnsName(name, true)) throw Error("Domain");
    names.add(name);
  }
  const ordered = [...domains].sort((a, b) => a.name.length - b.name.length);
  const groups = defaultProxy ? [{ include: null, exclude: [] }] : [];
  for (const { name, proxy } of ordered) {
    const current = groups.find((g) => inGroup(g, name));
    if (current && !proxy) current.exclude.push(name);
    if (!current && proxy) groups.push({ include: name, exclude: [] });
  }
  if (!groups.length) throw Error("Empty region scope");
  return groups;
}
const under = (name, root) => name === root || name.endsWith("." + root);
function inGroup(group, name) {
  return (!group.include || under(name, group.include)) && !group.exclude.some((x) => under(name, x));
}
function usesRegion(geo, url) {
  if (!geo || !url) return false;
  try {
    const parsed = new URL(url);
    const name = parsed.hostname.toLowerCase().replace(/\.$/, "");
    return /^https?:$/.test(parsed.protocol) && geo.groups.some((g) => inGroup(g, name));
  } catch {
    return false;
  }
}
function validateRegion(packet, scope) {
  const { country, zone, latitude, longitude, accuracy } = packet;
  if (
    typeof country !== "string" ||
    !/^[A-Z]{2}$/.test(country) ||
    ["XX", "ZZ"].includes(country) ||
    typeof zone !== "string" ||
    zone.length > 80 ||
    !/^(?:UTC|[A-Za-z_]+(?:\/[A-Za-z0-9_+-]+)+)$/.test(zone) ||
    !Number.isFinite(latitude) ||
    Math.abs(latitude) > 90 ||
    !Number.isFinite(longitude) ||
    Math.abs(longitude) > 180 ||
    !Number.isFinite(accuracy) ||
    accuracy <= 0 ||
    accuracy > 20038000
  )
    throw new Error("Invalid region");
  new Intl.DateTimeFormat("en", { timeZone: zone });
  const language = new Intl.Locale("und-" + country).maximize().language;
  if (!/^[a-z]{2,3}$/.test(language) || language === "und") throw new Error("Invalid locale");
  return {
    groups: scope ? scopeFor(scope) : [{ include: null, exclude: [] }],
    scoped: !!scope,
    country,
    zone,
    latitude,
    longitude,
    accuracy,
    language,
    locale: language + "-" + country,
  };
}

function languageHeader(geo) {
  const addRules = geo
    ? geo.groups.map((g, i) => ({
        id: ruleId + i,
        priority: 1,
        action: {
          type: "modifyHeaders",
          requestHeaders: [
            {
              header: "Accept-Language",
              operation: "set",
              value: geo.locale + "," + geo.language + ";q=0.9",
            },
          ],
        },
        condition: {
          ...(g.include ? { requestDomains: [g.include] } : {}),
          ...(g.exclude.length ? { excludedRequestDomains: g.exclude } : {}),
          regexFilter: "^https?://",
          resourceTypes: [
            "main_frame",
            "sub_frame",
            "stylesheet",
            "script",
            "image",
            "font",
            "object",
            "xmlhttprequest",
            "ping",
            "csp_report",
            "media",
            "other",
          ],
        },
      }))
    : [];
  return chrome.declarativeNetRequest.updateSessionRules({ removeRuleIds: allRuleIds, addRules });
}

function eligible(tab) {
  if (!tab || !Number.isInteger(tab.id) || tab.id < 0 || tab.incognito || tab.discarded) return false;
  const url = tab.url || tab.pendingUrl || "";
  return (
    /^https?:\/\//i.test(url) &&
    !/^https:\/\/(chromewebstore\.google\.com\/|chrome\.google\.com\/webstore)/i.test(url)
  );
}

// При регистрации Chrome принимает путь к локальному JS-файлу.
// Два файла с константами выбираются из комплекта расширения.
function scripts(geo) {
  return geo.groups.flatMap((group, i) => {
    const common = {
      matches: group.include ? ["*://*." + group.include + "/*"] : ["http://*/*", "https://*/*"],
      excludeMatches: group.exclude.map((name) => "*://*." + name + "/*"),
      runAt: "document_start",
      allFrames: true,
      matchOriginAsFallback: true,
      persistAcrossSessions: false,
    };
    return [
      { ...common, id: scriptId(ids[0], i), world: "ISOLATED", js: ["position.js"] },
      {
        ...common,
        id: scriptId(ids[1], i),
        world: "MAIN",
        js: [
          "data/country/" + geo.country + ".js",
          "data/zone/" + geo.zone.replaceAll("/", "~") + ".js",
          "page-region.js",
        ],
      },
    ];
  });
}

// Do not block new profiles or restoring other tabs on an unresponsive document.
async function updateOpenTabs(geo, version) {
  const tabs = (await chrome.tabs.query({})).filter(eligible);
  if (version !== generation) return;
  if (!geo) pagesPatched = false;
  await Promise.allSettled(
    tabs.map(async (tab) => {
      const target = { tabId: tab.id, allFrames: true };
      if (version !== generation) return;
      if (!geo || geo.scoped) {
        await Promise.allSettled(
          ["MAIN", "ISOLATED"].map((world) =>
            chrome.scripting.executeScript({
              target,
              world,
              injectImmediately: true,
              func: () => {
                globalThis[Symbol.for("relative.browser.remove")]?.();
              },
            }),
          ),
        );
      }
      // With domain rules, only let Chrome apply the registered scripts on navigation.
      // Avoid a race where an existing tab navigates to a direct site before injection.
      if (geo && !geo.scoped) {
        for (const script of scripts(geo)) {
          if (version !== generation) return;
          await chrome.scripting.executeScript({
            target,
            world: script.world,
            files: script.js,
            injectImmediately: true,
          });
        }
      }
    }),
  );
}

async function register(geo) {
  const api = chrome.scripting;
  const existing = await api.getRegisteredContentScripts({ ids: allIds });
  const wanted = geo ? scripts(geo) : [];
  if (geo && existing.length === wanted.length && wanted.every((s) => existing.some((x) => x.id === s.id))) {
    await api.updateContentScripts(wanted);
  } else {
    if (existing.length) await api.unregisterContentScripts({ ids: existing.map((item) => item.id) });
    if (geo) await api.registerContentScripts(wanted);
  }
  return existing.length;
}

async function restore(version, force) {
  const result = await Promise.allSettled([languageHeader(null), register(null)]);
  if (force || result[1].value || result[1].status === "rejected") pagesPatched = true;
  if (pagesPatched) updateOpenTabs(null, version).catch(() => {});
  if (result.some((r) => r.status === "rejected")) throw new Error("Failed to restore");
}

function show(next) {
  status = next;
  const ok = next === "ready" || next === "proxy";
  const error = ["error", "mismatch", "unavailable", "badLogin"].includes(next);
  chrome.action
    .setBadgeBackgroundColor({ color: ok ? "#37E3BE" : error ? "#FFBA75" : "#596980" })
    .catch(() => {});
  chrome.action
    .setBadgeText({ text: ok ? "ON" : error ? "!" : next === "pending" ? "…" : "" })
    .catch(() => {});
}

function select(state, geo = null) {
  const key = JSON.stringify([state, geo]);
  if (selected === key) return;
  selected = key;
  // Refuse coordinate requests immediately, even while Chrome is updating rules.
  active = null;
  const version = ++generation;
  show(geo ? "pending" : state);
  queue = queue.then(async () => {
    if (version !== generation) return;
    try {
      if (geo) {
        pagesPatched = true;
        await register(geo);
        if (version !== generation) return;
        await languageHeader(geo);
        if (version !== generation) return;
        active = geo;
        show("ready");
        updateOpenTabs(geo, version).catch(() => {});
      } else {
        await restore(version, false);
      }
    } catch {
      await restore(version, true).catch(() => {});
      if (version === generation) {
        selected = undefined;
        active = null;
        show("error");
      }
    }
  });
}

let desktopState = ["starting", null];
let standalone = false;
function desktopEvent(next, geo = null) {
  desktopState = [next, geo];
  if (!standalone) select(next, geo);
  else if (isTunnel()) solo.desktopStarted();
}
const isTunnel = () => ["pending", "ready", "mismatch", "unavailable", "direct"].includes(desktopState[0]);
function receiveDesktopPacket(packet) {
  if (packet?.state === "ready" || packet?.state === "scoped") {
    try {
      desktopEvent("ready", validateRegion(packet, desktopScope(packet)));
    } catch {
      desktopEvent("error");
    }
  } else {
    const known = ["direct", "desktop_off", "offline", "pending", "unavailable", "mismatch"];
    desktopEvent(known.includes(packet?.state) ? packet.state : "error");
  }
}

function connect() {
  if (port) return;
  let channel;
  try {
    channel = chrome.runtime.connectNative(host);
  } catch {
    desktopEvent("unlinked");
    return;
  }
  port = channel;
  const restartWatchdog = () => {
    clearTimeout(watchdog);
    watchdog = setTimeout(() => {
      if (port !== channel) return;
      port = null;
      desktopEvent("unlinked");
      channel.disconnect();
      connect();
    }, 16000);
  };
  restartWatchdog();
  channel.onDisconnect.addListener(() => {
    void chrome.runtime.lastError;
    if (port !== channel) return;
    clearTimeout(watchdog);
    port = null;
    desktopEvent("unlinked");
  });
  // The host sends snapshots automatically. It does not accept commands from Chrome.
  channel.onMessage.addListener((packet) => {
    if (port !== channel) return;
    restartWatchdog();
    receiveDesktopPacket(packet);
  });
}

function positionFor(url) {
  const secure = /^https:\/\/|^http:\/\/(?:localhost|127\.0\.0\.1|\[::1\])(?::\d+)?\//i.test(url || "");
  return active && secure && usesRegion(active, url)
    ? { latitude: active.latitude, longitude: active.longitude, accuracy: active.accuracy }
    : null;
}

chrome.runtime.onMessage.addListener((message, sender, reply) => {
  if (sender.id !== chrome.runtime.id) return;
  if (message?.type === "position" && eligible(sender.tab)) {
    reply(positionFor(sender.url));
    return;
  }
  if (sender.url !== chrome.runtime.getURL("popup.html")) return;
  if (message?.type === "solo") {
    solo.request(message).then(reply, (e) =>
      reply({
        error: e?.userMessage || "Не удалось выполнить действие. Проверьте разрешения и повторите.",
      }),
    );
    return true;
  }
  if (message?.type === "retry") connect();
  if (["status", "retry"].includes(message?.type)) {
    if (active?.scoped && message.url && !usesRegion(active, message.url)) reply({ status: "bypass" });
    else reply({ status, locale: active?.locale, zone: active?.zone, country: active?.country });
  }
});
chrome.alarms.onAlarm.addListener((alarm) => {
  if (alarm.name === retryName) connect();
});
async function start() {
  connect();
  if (!(await chrome.alarms.get(retryName))) await chrome.alarms.create(retryName, { periodInMinutes: 1 });
}
chrome.runtime.onStartup.addListener(start);
chrome.runtime.onInstalled.addListener(start);
// A restarted worker must never assume that the previous tunnel is still online.
select("starting");
if (typeof importScripts === "function") {
  importScripts("vault.js", "solo.js");
  solo.init();
}
start();
