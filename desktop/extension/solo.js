// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

/** @file Управление самостоятельным режимом в фоновом процессе расширения. */
/**
 * План работы прокси без реквизитов авторизации.
 * @typedef {Object} ProxyPlan
 * @property {string} script Сценарий PAC для текущего профиля.
 * @property {?string} lookupHost Хост проверки IP или null при выключенном регионе.
 * @property {?Object} routes Доменные ограничения или null для всех сайтов.
 */
"use strict";

/** Контроллер самостоятельного режима Chrome. */
const solo = (() => {
  const required = chrome.runtime.getManifest().optional_permissions;
  const scope = "regular_only",
    own = "controlled_by_this_extension";
  const rtcId = "block-rtc",
    retry = "relative-solo-refresh";
  let chain = Promise.resolve(),
    abort,
    geoVersion = 0,
    regionScript,
    busy = false,
    authAttached = false;

  /**
   * Поставить операцию в общую очередь настроек и авторизации.
   * @param {Function} fn Выполняемая операция.
   * @returns {Promise} Результат операции.
   */
  const run = (fn) => {
    const job = chain.then(fn);
    chain = job.catch(() => {});
    return job;
  };

  /**
   * Проверить доступность настроек прокси и разрешений расширения.
   * @returns {(boolean|Promise<boolean>)} Результат проверки разрешений.
   */
  const granted = () => !!chrome.proxy?.settings && chrome.permissions.contains({ permissions: required });

  /**
   * Отклонить команду с понятным пользователю сообщением.
   * @param {string} userMessage Пояснение к ошибке.
   */
  function fail(userMessage) {
    throw Object.assign(new Error("Input"), { userMessage });
  }

  /**
   * Проверить длину и допустимые символы строки.
   * @param {unknown} s Проверяемое значение.
   * @param {number} n Максимальная длина.
   * @returns {boolean} Признак непустой допустимой строки.
   */
  const text = (s, n) =>
    typeof s === "string" && s.length <= n && !!s.trim() && !/[\u0000-\u001f\u007f-\u009f]/.test(s);

  /**
   * Проверить профиль и сохранить прежний вход только для неизменного сервера.
   * @param {Object} input Поля формы.
   * @param {Object} [old] Предыдущий профиль.
   * @returns {Object} Проверенные данные для хранилища.
   */
  function profile(input, old) {
    const name = input.name?.trim(),
      scheme = input.scheme,
      host = desktopRoutes.hostname(input.host),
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

  /**
   * Подготовить PAC и область региона без данных входа.
   * @param {Object} bundle Настройки из хранилища.
   * @returns {?ProxyPlan} План активного профиля или null при его отсутствии.
   */
  function proxyPlan(bundle) {
    const p = bundle.profiles[bundle.active];
    if (!p) return null;
    if (!desktopRoutes.hostname(p.host)) fail("Сначала добавьте профиль.");
    const host = p.host.includes(":") ? "[" + p.host + "]" : p.host;
    const upstream = (p.scheme === "https" ? "HTTPS " : "PROXY ") + host + ":" + p.port;
    const policy = desktopRoutes.soloPolicy(bundle);
    return {
      script: pac(upstream, policy),
      lookupHost: policy.lookupHost,
      routes: policy.domains.length ? policy : null,
    };
  }

  /**
   * Собрать сценарий выбора прокси по самому точному доменному правилу.
   * @param {string} upstream Директива подключения к серверу.
   * @param {Object} policy Приоритеты доменов и проверки региона.
   * @returns {string} Текст функции FindProxyForURL.
   */
  function pac(upstream, { domains, defaultProxy, lookupHost }) {
    const rows = JSON.stringify(domains.map((r) => [r.name, r.proxy]));
    return (
      "function FindProxyForURL(url,host){var p=" +
      JSON.stringify(upstream) +
      ",r=" +
      rows +
      ';host=host.toLowerCase().replace(/\\.$/,"");' +
      (lookupHost ? "if(host===" + JSON.stringify(lookupHost) + ")return p;" : "") +
      'for(var i=0;i<r.length;i++){var n=r[i][0];if(host===n||host.slice(-n.length-1)==="."+n)return r[i][1]?p:"DIRECT";}return ' +
      (defaultProxy ? "p" : '"DIRECT"') +
      ";}"
    );
  }

  /**
   * Сверить текущие настройки Chrome с ожидаемым сценарием.
   * @param {?ProxyPlan} plan Подготовленный план подключения.
   * @returns {Promise<boolean>} Признак управления тем же сценарием PAC.
   */
  async function controlled(plan) {
    if (!plan || !chrome.proxy) return false;
    const current = await chrome.proxy.settings.get({});
    return (
      current.levelOfControl === own &&
      current.value.mode === "pac_script" &&
      current.value.pacScript?.data === plan.script
    );
  }

  /**
   * Применить выбранные ограничения WebRTC.
   * @param {string} mode Режим off, udp или block.
   * @returns {Promise<void>} Завершение настройки.
   */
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

  /** Отменить поиск региона и отложенные повторы. */
  function stopLookup() {
    ++geoVersion;
    abort?.abort();
    abort = null;
    chrome.alarms.clear(retry).catch(() => {});
  }

  /**
   * Освободить настройки браузера и сбросить состояние авторизации.
   * @returns {Promise<void>} Завершение отключения.
   */
  async function clear() {
    stopLookup();
    regionScript = undefined;
    if (chrome.proxy) await chrome.proxy.settings.clear({ scope });
    await rtc("off");
    await chrome.storage.local.remove("soloActive");
    await chrome.storage.session.remove(["attempts", "authError"]);
    if (standalone) select("standby");
  }

  /**
   * Включить прокси и проверить применение правил.
   * @param {Object} bundle Сохранённые профили и настройки.
   * @returns {Promise<ProxyPlan>} Применённый план.
   */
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

  /**
   * Запустить поиск региона без блокировки очереди авторизации.
   * @param {ProxyPlan} plan Активный план подключения.
   */
  function lookup(plan) {
    stopLookup();
    if (!plan.lookupHost) {
      select("proxy");
      return;
    }
    const lookupVersion = geoVersion;
    // Повторная проверка того же PAC не должна снимать действующий регион со страниц.
    if (!active || regionScript !== plan.script) select("pending");
    abort = new AbortController();
    const waiting = abort;
    const timer = setTimeout(() => waiting.abort(), 9500);
    Promise.resolve(chrome.alarms.create(retry, { periodInMinutes: 10 })).catch(() => {});
    (async () => {
      if (!(await controlled(plan))) throw Error("PAC changed");
      if (lookupVersion !== geoVersion) return;
      const response = await fetch("https://" + plan.lookupHost + "/v1/ip/geo.json", {
        signal: waiting.signal,
        credentials: "omit",
        cache: "no-store",
        redirect: "error",
        referrerPolicy: "no-referrer",
      });
      if (!response.ok) throw Error();
      const location = await response.json();
      const geo = regionFromLocation(location, plan.routes);
      if (!(await controlled(plan))) throw Error("PAC changed");
      if (lookupVersion !== geoVersion || !standalone || isTunnel()) return;
      regionScript = plan.script;
      select("ready", geo);
    })()
      .catch(() => {
        if (lookupVersion === geoVersion && standalone && !isTunnel()) select("unavailable");
      })
      .finally(() => clearTimeout(timer));
  }

  /**
   * Преобразовать ответ GeoJS в настройки региона.
   * @param {Object} location Ответ сервиса.
   * @param {?Object} routes Ограничения по сайтам.
   * @returns {Object} Проверенный регион с точностью в метрах.
   */
  function regionFromLocation(location, routes) {
    /**
     * Прочитать числовое поле сервиса.
     * @param {unknown} v Исходное значение.
     * @returns {number} Число или NaN при ошибке.
     */
    const number = (v) => (typeof v === "number" || (typeof v === "string" && v.trim()) ? Number(v) : NaN);
    const accuracy = number(location.accuracy);
    return validateRegion(
      {
        country: location.country_code,
        zone: location.timezone,
        latitude: number(location.latitude),
        longitude: number(location.longitude),
        accuracy: accuracy > 0 ? Math.min(accuracy, 20038) * 1000 : 50000,
      },
      routes,
    );
  }

  /**
   * Проверить адрес, активный PAC и повторы авторизации.
   * @param {Object} details Сведения о запросе авторизации.
   * @returns {Promise<Object>} Данные для прокси, отказ или пустой ответ.
   */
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
      desktopRoutes.hostname(details.challenger.host) !== activeProfile.host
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

  /**
   * Отобрать запросы авторизации прокси вне режима инкогнито.
   * @param {Object} details Событие Chrome.
   * @param {Function} done Обработчик ответа браузеру.
   */
  function authListener(details, done) {
    if (details.isProxy !== true || details.incognito) return done({});
    run(() => handleAuthChallenge(details)).then(done, () => done({ cancel: true }));
  }

  /** Зарегистрировать обработчик авторизации один раз. */
  function attach() {
    if (!chrome.webRequest?.onAuthRequired || authAttached) return;
    try {
      chrome.webRequest.onAuthRequired.addListener(authListener, { urls: ["http://*/*", "https://*/*"] }, [
        "asyncBlocking",
      ]);
      authAttached = true;
    } catch {}
  }

  /**
   * Вернуть управление подключением клиенту Desktop.
   * @returns {Promise<void>} Завершение переключения режима.
   */
  async function modeDesktop() {
    if (standalone) await clear();
    await chrome.storage.local.set({ mode: "desktop" });
    standalone = false;
    select(...desktopState);
    connect();
  }

  /** Запланировать выход из самостоятельного режима при запуске туннеля. */
  function desktopStarted() {
    if (busy) return;
    busy = true;
    run(async () => {
      if (standalone && isTunnel()) await modeDesktop();
    })
      .catch(() => select("error"))
      .finally(() => (busy = false));
  }

  /**
   * Восстановить самостоятельный режим по сохранённым настройкам.
   * @returns {Promise<void>} Завершение сверки с браузером.
   */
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

  /** Подключить обработчики разрешений и восстановления состояния. */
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

  /**
   * Проверить разрешения и включить самостоятельный режим.
   * @returns {Promise<void>} Готовность к выбору профиля.
   */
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

  /**
   * Изменить список профилей или активную запись.
   * @param {Object} bundle Настройки для обновления.
   * @param {Object} message Команда редактора профилей.
   */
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

  /**
   * Заменить или удалить правило нормализованного домена.
   * @param {Object} rules Набор маршрутов.
   * @param {Object} message Команда редактора сайтов.
   */
  function editDomain(rules, message) {
    const name = desktopRoutes.hostname(message.name, true);
    if (!name) fail("Введите домен или ссылку на сайт.");
    const items = rules.items.filter((item) => item.name !== name);
    if (!message.remove) items.push({ kind: "domain", name, proxy: message.proxy === true });
    if (items.length > maxDomains) fail(`Можно добавить до ${maxDomains} сайтов.`);
    rules.items = items;
  }

  /**
   * Перепроверить список с панели перед единственной записью всех правок.
   * @param {Object} draft Локальный черновик правил.
   * @returns {Object} Канонические доменные правила без посторонних полей.
   */
  function checkedRules(draft) {
    if (
      typeof draft?.defaultProxy !== "boolean" ||
      !Array.isArray(draft.items) ||
      draft.items.length > maxDomains
    )
      fail("Проверьте правила сайтов.");
    const names = new Set();
    const items = draft.items.map((row) => {
      const name = desktopRoutes.hostname(row?.name, true);
      if (!name || row.kind !== "domain" || typeof row.proxy !== "boolean")
        fail("Проверьте домен и маршрут.");
      if (names.has(name)) fail("Правило для этого сайта уже существует.");
      names.add(name);
      return { kind: "domain", name, proxy: row.proxy };
    });
    return { defaultProxy: draft.defaultProxy, items };
  }

  /**
   * Применить команду к отключённому профилю.
   * @param {Object} bundle Настройки для изменения.
   * @param {Object} message Проверяемая команда.
   */
  function editSettings(bundle, message) {
    switch (message.command) {
      case "save":
      case "remove":
      case "choose":
        return editProfile(bundle, message);
      case "rules":
        bundle.rules = checkedRules(message.rules);
        return;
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

  /**
   * Подготовить разрешённые поля для окна расширения.
   * @param {Object} bundle Локальные настройки.
   * @param {boolean} enabled Признак активного прокси.
   * @returns {Object} Снимок профилей и правил без логинов и паролей.
   */
  function popupState(bundle, enabled) {
    const profiles = bundle.profiles.map(({ name, host, scheme, port }) => ({ name, host, scheme, port }));
    const { active, rules, autoRegion, rtc } = bundle;
    return { mode: "solo", enabled, profiles, active, rules, autoRegion, rtc };
  }

  /**
   * Сверить выбор открытой панели с последней записью в очереди до установки PAC.
   * @param {Object} bundle Текущие настройки самостоятельного режима.
   * @param {Object} expected Видимые поля выбранного профиля и направление по умолчанию.
   * @returns {boolean} Можно применить именно показанный в панели выбор.
   */
  function matchesSelection(bundle, expected) {
    const saved = bundle.profiles[bundle.active];
    const shown = expected?.profile;
    return Boolean(
      saved &&
      shown &&
      saved.name === shown.name &&
      saved.scheme === shown.scheme &&
      saved.host === shown.host &&
      saved.port === shown.port &&
      bundle.rules.defaultProxy === expected.defaultProxy &&
      (expected.items === undefined ||
        JSON.stringify(expected.items) === JSON.stringify(bundle.rules.items)) &&
      (expected.rtc === undefined ||
        (expected.rtc === bundle.rtc && expected.autoRegion === bundle.autoRegion)),
    );
  }

  /**
   * Обработать команду и сверить итоговое состояние браузера.
   * @param {Object} message Команда из окна расширения.
   * @returns {Promise<Object>} Состояние для повторной отрисовки.
   */
  async function handleStandaloneCommand(message) {
    const { command } = message;
    const bundle = await vault.read();
    const { soloActive } = await chrome.storage.local.get("soloActive");
    let plan;
    if (command === "stop") await clear();
    else if (command === "start" && !soloActive) {
      if (message.expected !== undefined && !matchesSelection(bundle, message.expected)) {
        return {
          error: "Настройки изменились. Проверьте профиль и маршрут перед подключением.",
          current: popupState(bundle, false),
        };
      }
      plan = await activate(bundle);
    } else if (!["info", "mode", "start"].includes(command)) {
      if (soloActive) fail("Сначала отключите прокси в Chrome.");
      if (
        message.before !== undefined &&
        JSON.stringify(message.before) !== JSON.stringify(popupState(bundle, false))
      )
        return {
          error: "Настройки изменились в другом окне. Проверьте их ещё раз.",
          current: popupState(bundle, false),
        };
      editSettings(bundle, message);
      await vault.save(bundle);
    }

    const enabled = !!(await chrome.storage.local.get("soloActive")).soloActive;
    if (enabled && !(await controlled(plan ?? proxyPlan(bundle)))) {
      await clear();
      fail("Chrome сменил настройки прокси. Проверьте другие расширения.");
    }
    return popupState(bundle, enabled);
  }

  /**
   * Выполнить команду с учётом режима и разрешений.
   * @param {Object} message Запрос из окна расширения.
   * @returns {Promise<Object>} Новое состояние интерфейса.
   */
  function request(message) {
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

      return handleStandaloneCommand(message);
    });
  }

  return { init, request, desktopStarted };
})();
