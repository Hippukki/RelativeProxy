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
      if (result === "localhost" || result.endsWith(".localhost")) return "";
      return validDnsName(result, site) ? result : "";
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
  // Keep the PAC text and region scope together for one operation. Neither needs credentials.
  function proxyPlan(bundle) {
    const p = bundle.profiles[bundle.active];
    if (!p) return null;
    if (!hostname(p.host)) fail("Сначала добавьте профиль.");
    const host = p.host.includes(":") ? "[" + p.host + "]" : p.host;
    const upstream = (p.scheme === "https" ? "HTTPS " : "PROXY ") + host + ":" + p.port;
    const domains = bundle.rules.items
      .filter((x) => x.kind === "domain")
      .sort((a, b) => b.name.length - a.name.length);
    const { defaultProxy } = bundle.rules;
    const { autoRegion } = bundle;
    return {
      script: pac(upstream, domains, defaultProxy, autoRegion),
      autoRegion,
      routes: domains.length ? { defaultProxy, domains } : null,
    };
  }
  function pac(upstream, domains, defaultProxy, autoRegion) {
    // Data literals only. Never put credentials into PAC or append a DIRECT fallback.
    const rows = JSON.stringify(domains.map((r) => [r.name, r.proxy]));
    return (
      "function FindProxyForURL(url,host){var p=" +
      JSON.stringify(upstream) +
      ",r=" +
      rows +
      ';host=host.toLowerCase().replace(/\\.$/,"");' +
      (autoRegion ? 'if(host==="get.geojs.io")return p;' : "") +
      'for(var i=0;i<r.length;i++){var n=r[i][0];if(host===n||host.slice(-n.length-1)==="."+n)return r[i][1]?p:"DIRECT";}return ' +
      (defaultProxy ? "p" : '"DIRECT"') +
      ";}"
    );
  }
  async function controlled(plan) {
    if (!plan || !chrome.proxy) return false;
    const current = await chrome.proxy.settings.get({});
    return (
      current.levelOfControl === own &&
      current.value.mode === "pac_script" &&
      current.value.pacScript?.data === plan.script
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
  async function activate(bundle) {
    if (isTunnel()) fail("Сначала отключите туннель в Desktop или выберите «С Desktop».");
    const setting = await chrome.proxy.settings.get({});
    if (setting.levelOfControl !== "controllable_by_this_extension")
      fail("Настройками прокси управляет другое расширение или политика Chrome.");
    if (!bundle.rules.defaultProxy && !bundle.rules.items.some((x) => x.proxy))
      fail("Добавьте сайт в список «Через прокси».");
    const plan = proxyPlan(bundle);
    if (!plan) fail("Сначала добавьте профиль.");
    try {
      await rtc(bundle.rtc);
      await chrome.storage.session.set({ attempts: [], authError: false });
      await chrome.proxy.settings.set({
        scope,
        value: { mode: "pac_script", pacScript: { mandatory: true, data: plan.script } },
      });
      if (!(await controlled(plan))) fail("Chrome не применил правила. Проверьте разрешения.");
      await chrome.storage.local.set({ soloActive: true });
      if (isTunnel()) fail("Включён Desktop. Выберите «С Desktop».");
      lookup(plan);
      return plan;
    } catch (e) {
      await clear();
      throw e;
    }
  }
  function lookup(plan) {
    stopLookup();
    if (!plan.autoRegion) {
      select("proxy");
      return;
    }
    const lookupVersion = geoVersion;
    select("pending");
    abort = new AbortController();
    const waiting = abort;
    const timer = setTimeout(() => waiting.abort(), 9500);
    Promise.resolve(chrome.alarms.create(retry, { periodInMinutes: 10 })).catch(() => {});
    // Never hold the authentication queue while the proxy may issue a 407 challenge.
    (async () => {
      if (!(await controlled(plan)) || lookupVersion !== geoVersion) return;
      const response = await fetch("https://get.geojs.io/v1/ip/geo.json", {
        signal: waiting.signal,
        credentials: "omit",
        cache: "no-store",
        redirect: "error",
        referrerPolicy: "no-referrer",
      });
      if (!response.ok) throw Error();
      const location = await response.json();
      const number = (v) => (typeof v === "number" || (typeof v === "string" && v.trim()) ? Number(v) : NaN);
      const accuracy = number(location.accuracy);
      const geo = validateRegion(
        {
          country: location.country_code,
          zone: location.timezone,
          latitude: number(location.latitude),
          longitude: number(location.longitude),
          accuracy: accuracy > 0 ? Math.min(accuracy, 20038) * 1000 : 50000,
        },
        plan.routes,
      );
      if ((await controlled(plan)) && lookupVersion === geoVersion && standalone) select("ready", geo);
    })()
      .catch(() => {
        if (lookupVersion === geoVersion && standalone) select("unavailable");
      })
      .finally(() => clearTimeout(timer));
  }
  async function handleAuthChallenge(details) {
    if (
      !standalone ||
      isTunnel() ||
      !details.challenger ||
      !(await chrome.storage.local.get("soloActive")).soloActive
    )
      return {};
    const bundle = await vault.read(),
      activeProfile = bundle.profiles[bundle.active];
    if (
      !activeProfile ||
      details.challenger.port !== activeProfile.port ||
      hostname(details.challenger.host) !== activeProfile.host
    )
      return {};
    const plan = proxyPlan(bundle);
    if (!(await controlled(plan))) return {};
    const { attempts = [], authError } = await chrome.storage.session.get(["attempts", "authError"]);
    if (authError) return { cancel: true };
    if (attempts.includes(details.requestId)) {
      await chrome.storage.session.set({ authError: true, attempts: [] });
      stopLookup();
      select("badLogin");
      return { cancel: true };
    }
    await chrome.storage.session.set({ attempts: [...attempts.slice(-127), details.requestId] });
    if (!standalone || isTunnel() || !(await controlled(plan))) return { cancel: true };
    return { authCredentials: { username: activeProfile.username, password: activeProfile.password } };
  }
  function authListener(details, done) {
    if (details.isProxy !== true || details.incognito) return done({});
    run(() => handleAuthChallenge(details)).then(done, () => done({ cancel: true }));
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
    const plan = soloActive ? proxyPlan(await vault.read()) : null;
    if (await controlled(plan)) {
      if ((await chrome.storage.session.get("authError")).authError) select("badLogin");
      else lookup(plan);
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
  async function enableStandalone() {
    if (isTunnel()) fail("Desktop уже подключён. Для самостоятельного режима отключите туннель на ПК.");
    if (!(await granted()))
      fail("Для самостоятельного режима разрешите авторизацию на прокси и управление WebRTC.");
    attach();
    if (!authAttached) fail("Авторизация на прокси недоступна. Проверьте разрешения расширения в Chrome.");
    await chrome.storage.local.set({ mode: "solo" });
    standalone = true;
    select("standby");
  }

  function editProfile(bundle, message) {
    const { index, command } = message;
    const { profiles } = bundle;
    const exists = Number.isInteger(index) && index >= 0 && index < profiles.length;
    if (command === "save") {
      if (!exists && (index !== -1 || profiles.length >= 64)) fail("Можно создать до 64 профилей.");
      const value = profile(message.value, profiles[index]);
      if (profiles.some((item, i) => i !== index && item.name.toLowerCase() === value.name.toLowerCase()))
        fail("Название уже занято.");

      bundle.active = exists ? index : profiles.length;
      profiles[bundle.active] = value;
      return;
    }

    if (!exists) fail("Профиль не найден.");
    if (command === "remove") {
      profiles.splice(index, 1);
      bundle.active = 0;
    } else {
      bundle.active = index;
    }
  }

  function editDomain(rules, message) {
    const name = hostname(message.name, true);
    if (!name) fail("Введите домен или ссылку на сайт.");
    const items = rules.items.filter((item) => item.name !== name);
    if (!message.remove) items.push({ kind: "domain", name, proxy: message.proxy === true });
    if (items.length > maxDomains) fail(`Можно добавить до ${maxDomains} сайтов.`);
    rules.items = items;
  }

  function editSettings(bundle, message) {
    switch (message.command) {
      case "save":
      case "remove":
      case "choose":
        return editProfile(bundle, message);
      case "settings":
        if (!["off", "udp", "block"].includes(message.rtc)) fail("Проверьте настройки WebRTC.");
        bundle.autoRegion = message.autoRegion === true;
        bundle.rtc = message.rtc;
        return;
      case "default":
        bundle.rules.defaultProxy = message.proxy === true;
        return;
      case "domain":
        return editDomain(bundle.rules, message);
      default:
        fail("Неизвестная команда.");
    }
  }

  // Explicit allowlist. The popup never receives credentials from the vault.
  function popupState(bundle, enabled) {
    const profiles = bundle.profiles.map(({ name, host, scheme, port }) => ({ name, host, scheme, port }));
    const { active, rules, autoRegion, rtc } = bundle;
    return { mode: "solo", enabled, profiles, active, rules, autoRegion, rtc };
  }

  function request(message) {
    // All changes and proxy authentication share this queue.
    return run(async () => {
      const { command } = message;
      if (command === "mode") {
        if (message.mode === "desktop") await modeDesktop();
        else await enableStandalone();
      }
      if (!standalone) return { mode: "desktop" };
      if (!(await granted())) {
        await modeDesktop();
        return { mode: "desktop" };
      }

      const bundle = await vault.read();
      const { soloActive } = await chrome.storage.local.get("soloActive");
      let plan;
      if (command === "stop") await clear();
      else if (command === "start" && !soloActive) plan = await activate(bundle);
      else if (!["info", "mode", "start"].includes(command)) {
        if (soloActive) fail("Сначала отключите прокси в Chrome.");
        editSettings(bundle, message);
        await vault.save(bundle);
      }

      const enabled = !!(await chrome.storage.local.get("soloActive")).soloActive;
      if (enabled && !(await controlled(plan ?? proxyPlan(bundle)))) {
        await clear();
        fail("Chrome сменил настройки прокси. Проверьте другие расширения.");
      }
      return popupState(bundle, enabled);
    });
  }

  return { init, request, desktopStarted };
})();
