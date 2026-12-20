"use strict";
// This file only runs in the extension service worker. Never send a secret to a tab or native host.
const solo = (() => {
  // Chrome requires proxy at install time. Only the standalone extras can be requested later.
  const required = chrome.runtime.getManifest().optional_permissions;
  const scope = "regular_only",
    own = "controlled_by_this_extension";
  const rtcId = "block-rtc",
    retry = "relative-solo-refresh";
  let chain = Promise.resolve(),
    abort,
    geoVersion = 0,
    busy = false,
    authAttached = false;
  const run = (fn) => {
    const job = chain.then(fn);
    chain = job.catch(() => {});
    return job;
  };
  const granted = () => !!chrome.proxy?.settings && chrome.permissions.contains({ permissions: required });
  function fail(userMessage) {
    throw Object.assign(new Error("Input"), { userMessage });
  }
  const text = (s, n) =>
    typeof s === "string" && s.length <= n && !!s.trim() && !/[\u0000-\u001f\u007f-\u009f]/.test(s);
  function hostname(value, site = false) {
    try {
      let raw = value.trim().toLowerCase();
      if (site && /^https?:\/\//.test(raw)) {
        const url = new URL(raw);
        if (url.username || url.password) return "";
        raw = url.hostname;
      }
      if (site) raw = raw.replace(/^\*\./, "");
      raw = raw.replace(/\.$/, "");
      if (!raw || /[\\/@#?%\s]/.test(raw)) return "";
      if (raw.includes(":")) {
        if (site) return "";
        const literal = raw.startsWith("[") ? raw : "[" + raw + "]";
        if (!/^\[[a-f0-9:.]+\]$/.test(literal)) return "";
        const ip = new URL("http://" + literal).hostname.slice(1, -1);
        return ["::", "::1"].includes(ip) ? "" : ip;
      }
      const result = new URL("http://" + raw).hostname;
      if (/^[0-9.]+$/.test(result) && (raw !== result || site || /^(0|127)\./.test(result))) return "";
      if (site && (!result.includes(".") || /^\d+$/.test(result.split(".").at(-1)))) return "";
      if (
        result === "localhost" ||
        result.endsWith(".localhost") ||
        result.length > 253 ||
        result.split(".").some((l) => !/^[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?$/.test(l))
      )
        return "";
      return result;
    } catch {
      return "";
    }
  }
  function profile(input, old) {
    const name = input.name?.trim(),
      scheme = input.scheme,
      host = hostname(input.host),
      port = Number(input.port);
    if (!text(name, 28) || /\p{Cf}/u.test(name)) fail("Введите название до 28 символов.");
    if (!["https", "http"].includes(scheme) || !host) fail("Укажите адрес прокси без порта и протокола.");
    if (!Number.isInteger(port) || port < 1 || port > 65535) fail("Укажите порт от 1 до 65535.");
    let { username, password } = input;
    if (old && !username && !password && old.host === host && old.port === port && old.scheme === scheme)
      ({ username, password } = old);
    if (
      !text(username, 256) ||
      username.includes(":") ||
      typeof password !== "string" ||
      !password ||
      password.length > 768 ||
      /[\u0000-\u001f\u007f-\u009f]/.test(password)
    )
      fail("Введите логин без двоеточия и пароль. При смене сервера введите их заново.");
    return { name, scheme, host, port, username, password };
  }
  function pac(bundle) {
    const p = bundle.profiles[bundle.active];
    if (!p || !hostname(p.host)) fail("Сначала добавьте профиль.");
    const host = p.host.includes(":") ? "[" + p.host + "]" : p.host;
    const upstream = (p.scheme === "https" ? "HTTPS " : "PROXY ") + host + ":" + p.port;
    const items = bundle.rules.items
      .filter((x) => x.kind === "domain")
      .sort((a, b) => b.name.length - a.name.length);
    // Data literals only. Never put credentials into PAC or append a DIRECT fallback.
    const rows = JSON.stringify(items.map((r) => [r.name, r.proxy]));
    return (
      "function FindProxyForURL(url,host){var p=" +
      JSON.stringify(upstream) +
      ",r=" +
      rows +
      ';host=host.toLowerCase().replace(/\\.$/,"");' +
      (bundle.autoRegion ? 'if(host==="get.geojs.io")return p;' : "") +
      'for(var i=0;i<r.length;i++){var n=r[i][0];if(host===n||host.slice(-n.length-1)==="."+n)return r[i][1]?p:"DIRECT";}return ' +
      (bundle.rules.defaultProxy ? "p" : '"DIRECT"') +
      ";}"
    );
  }
  async function controlled(bundle) {
    if (!bundle.profiles.length || !chrome.proxy) return false;
    const current = await chrome.proxy.settings.get({});
    return (
      current.levelOfControl === own &&
      current.value.mode === "pac_script" &&
      current.value.pacScript?.data === pac(bundle)
    );
  }
  async function rtc(mode) {
    const policy = chrome.privacy?.network?.webRTCIPHandlingPolicy;
    const scripts = await chrome.scripting.getRegisteredContentScripts({ ids: [rtcId] });
    if (mode === "off") {
      if (policy) await policy.clear({ scope });
    } else {
      if (!policy) fail("Нет разрешения для WebRTC.");
      await policy.set({ scope, value: "disable_non_proxied_udp" });
      if ((await policy.get({})).value !== "disable_non_proxied_udp")
        fail("Политика браузера не даёт изменить WebRTC.");
    }
    if (mode === "block" && !scripts.length)
      await chrome.scripting.registerContentScripts([
        {
          id: rtcId,
          js: ["block-rtc.js"],
          matches: ["http://*/*", "https://*/*"],
          world: "MAIN",
          runAt: "document_start",
          allFrames: true,
          matchOriginAsFallback: true,
          persistAcrossSessions: true,
        },
      ]);
    if (mode !== "block" && scripts.length) await chrome.scripting.unregisterContentScripts({ ids: [rtcId] });
  }
  function stopLookup() {
    ++geoVersion;
    abort?.abort();
    abort = null;
    chrome.alarms.clear(retry).catch(() => {});
  }
  async function clear() {
    stopLookup();
    if (chrome.proxy) await chrome.proxy.settings.clear({ scope });
    await rtc("off");
    await chrome.storage.local.remove("soloActive");
    await chrome.storage.session.remove(["attempts", "authError"]);
    if (standalone) select("standby");
  }
  async function activate(b) {
    if (isTunnel()) fail("Сначала отключите туннель в Desktop или выберите «С Desktop».");
    const setting = await chrome.proxy.settings.get({});
    if (setting.levelOfControl !== "controllable_by_this_extension")
      fail("Настройками прокси управляет другое расширение или политика Chrome.");
    if (!b.rules.defaultProxy && !b.rules.items.some((x) => x.proxy))
      fail("Добавьте сайт в список «Через прокси».");
    const script = pac(b);
    try {
      await rtc(b.rtc);
      await chrome.storage.session.set({ attempts: [], authError: false });
      await chrome.proxy.settings.set({
        scope,
        value: { mode: "pac_script", pacScript: { mandatory: true, data: script } },
      });
      if (!(await controlled(b))) fail("Chrome не применил правила. Проверьте разрешения.");
      await chrome.storage.local.set({ soloActive: true });
      if (isTunnel()) fail("Включён Desktop. Выберите «С Desktop».");
      lookup(b);
    } catch (e) {
      await clear();
      throw e;
    }
  }
  function lookup(b) {
    stopLookup();
    if (!b.autoRegion) {
      select("proxy");
      return;
    }
    const ver = geoVersion;
    select("pending");
    abort = new AbortController();
    const waiting = abort;
    const timer = setTimeout(() => waiting.abort(), 9500);
    Promise.resolve(chrome.alarms.create(retry, { periodInMinutes: 10 })).catch(() => {});
    // Never hold the authentication queue while the proxy may issue a 407 challenge.
    (async () => {
      if (!(await controlled(b)) || ver !== geoVersion) return;
      const response = await fetch("https://get.geojs.io/v1/ip/geo.json", {
        signal: waiting.signal,
        credentials: "omit",
        cache: "no-store",
        redirect: "error",
        referrerPolicy: "no-referrer",
      });
      if (!response.ok) throw Error();
      const d = await response.json();
      const domains = b.rules.items
        .filter((r) => r.kind === "domain")
        .map((r) => (r.proxy ? "+" : "-") + r.name);
      const n = (v) => (typeof v === "number" || (typeof v === "string" && v.trim()) ? Number(v) : NaN);
      const geo = validate({
        state: domains.length ? "scoped" : "ready",
        defaultProxy: b.rules.defaultProxy,
        domains,
        country: d.country_code,
        zone: d.timezone,
        latitude: n(d.latitude),
        longitude: n(d.longitude),
        accuracy: n(d.accuracy) > 0 ? Math.min(n(d.accuracy), 20038) * 1000 : 50000,
      });
      if ((await controlled(b)) && ver === geoVersion && standalone) select("ready", geo);
    })()
      .catch(() => {
        if (ver === geoVersion && standalone) select("unavailable");
      })
      .finally(() => clearTimeout(timer));
  }
  async function auth(d) {
    if (
      !standalone ||
      isTunnel() ||
      !d.challenger ||
      !(await chrome.storage.local.get("soloActive")).soloActive
    )
      return {};
    const b = await vault.read(),
      p = b.profiles[b.active];
    if (
      !p ||
      d.challenger.port !== p.port ||
      hostname(d.challenger.host) !== p.host ||
      !(await controlled(b))
    )
      return {};
    const { attempts = [], authError } = await chrome.storage.session.get(["attempts", "authError"]);
    if (authError) return { cancel: true };
    if (attempts.includes(d.requestId)) {
      await chrome.storage.session.set({ authError: true, attempts: [] });
      stopLookup();
      select("badLogin");
      return { cancel: true };
    }
    await chrome.storage.session.set({ attempts: [...attempts.slice(-127), d.requestId] });
    if (!standalone || isTunnel() || !(await controlled(b))) return { cancel: true };
    return { authCredentials: { username: p.username, password: p.password } };
  }
  function authListener(d, done) {
    if (d.isProxy !== true || d.incognito) return done({});
    run(() => auth(d)).then(done, () => done({ cancel: true }));
  }
  function attach() {
    if (!chrome.webRequest?.onAuthRequired || authAttached) return;
    try {
      chrome.webRequest.onAuthRequired.addListener(authListener, { urls: ["http://*/*", "https://*/*"] }, [
        "asyncBlocking",
      ]);
      authAttached = true;
    } catch {}
  }
  async function modeDesktop() {
    if (standalone) await clear();
    await chrome.storage.local.set({ mode: "desktop" });
    standalone = false;
    select(...desktopState);
    connect();
  }
  function desktopStarted() {
    if (busy) return;
    busy = true;
    run(async () => {
      if (standalone && isTunnel()) await modeDesktop();
    })
      .catch(() => select("error"))
      .finally(() => (busy = false));
  }
  async function load() {
    const { mode, soloActive } = await chrome.storage.local.get(["mode", "soloActive"]);
    if (mode !== "solo") return;
    standalone = true;
    if (!(await granted()) || isTunnel()) {
      await modeDesktop();
      return;
    }
    attach();
    const b = await vault.read();
    if (soloActive && (await controlled(b))) {
      if ((await chrome.storage.session.get("authError")).authError) select("badLogin");
      else lookup(b);
    } else {
      await clear();
    }
  }
  function init() {
    attach();
    chrome.permissions.onAdded.addListener(attach);
    chrome.permissions.onRemoved.addListener((p) => {
      if (!p.permissions?.some((k) => required.includes(k))) return;
      authAttached = false;
      run(modeDesktop).catch(() => select("error"));
    });
    chrome.alarms.onAlarm.addListener((a) => {
      if (a.name === retry && standalone) run(load).catch(() => select("error"));
    });
    run(load).catch(() => select("error"));
  }
  function request(m) {
    return run(async () => {
      if (m.command === "mode") {
        if (m.mode === "desktop") await modeDesktop();
        else {
          if (isTunnel()) fail("Desktop уже подключён. Для самостоятельного режима отключите туннель на ПК.");
          if (!(await granted()))
            fail("Для самостоятельного режима разрешите авторизацию на прокси и управление WebRTC.");
          attach();
          if (!authAttached)
            fail("Авторизация на прокси недоступна. Проверьте разрешения расширения в Chrome.");
          await chrome.storage.local.set({ mode: "solo" });
          standalone = true;
          select("standby");
        }
      }
      if (!standalone) return { mode: "desktop" };
      if (!(await granted())) {
        await modeDesktop();
        return { mode: "desktop" };
      }
      const b = await vault.read();
      const on = !!(await chrome.storage.local.get("soloActive")).soloActive;
      if (m.command === "stop") await clear();
      else if (m.command === "start" && !on) await activate(b);
      else if (!["info", "mode", "start"].includes(m.command)) {
        if (on) fail("Сначала отключите прокси в Chrome.");
        const i = m.index;
        const exists = Number.isInteger(i) && i >= 0 && i < b.profiles.length;
        switch (m.command) {
          case "save": {
            if (!exists && (i !== -1 || b.profiles.length >= 64)) fail("Можно создать до 64 профилей.");
            const value = profile(m.value, b.profiles[i]);
            if (b.profiles.some((p, j) => j !== i && p.name.toLowerCase() === value.name.toLowerCase()))
              fail("Название уже занято.");
            if (exists) {
              b.profiles[i] = value;
              b.active = i;
            } else b.active = b.profiles.push(value) - 1;
            break;
          }
          case "remove":
            if (!exists) fail("Профиль не найден.");
            b.profiles.splice(i, 1);
            b.active = 0;
            break;
          case "choose":
            if (!exists) fail("Профиль не найден.");
            b.active = i;
            break;
          case "settings":
            if (!["off", "udp", "block"].includes(m.rtc)) fail("Проверьте настройки WebRTC.");
            b.autoRegion = m.autoRegion === true;
            b.rtc = m.rtc;
            break;
          case "default":
            b.rules.defaultProxy = m.proxy === true;
            break;
          case "domain": {
            const name = hostname(m.name, true);
            if (!name) fail("Введите домен или ссылку на сайт.");
            const list = b.rules.items.filter((x) => x.name !== name);
            if (!m.remove) list.push({ kind: "domain", name, proxy: m.proxy === true });
            if (list.length > 128) fail("Можно добавить до 128 сайтов.");
            b.rules.items = list;
            break;
          }
          default:
            fail("Неизвестная команда.");
        }
        await vault.save(b);
      }
      const enabled = !!(await chrome.storage.local.get("soloActive")).soloActive;
      if (enabled && !(await controlled(b))) {
        await clear();
        fail("Chrome сменил настройки прокси. Проверьте другие расширения.");
      }
      const profiles = b.profiles.map(({ name, host, scheme, port }) => ({ name, host, scheme, port }));
      return {
        mode: "solo",
        enabled,
        profiles,
        active: b.active,
        rules: b.rules,
        autoRegion: b.autoRegion,
        rtc: b.rtc,
      };
    });
  }
  return { init, request, desktopStarted };
})();
