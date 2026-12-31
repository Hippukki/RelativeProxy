// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

/** @file Фоновый обработчик региона и явного перехода к проверке маршрута в Desktop. */
/**
 * Область применения региона в Chrome.
 * @typedef {Object} RegionGroup
 * @property {?string} include Домен с поддоменами или null для всех узлов.
 * @property {string[]} exclude Поддеревья с прямым подключением.
 * @property {string[]} [hosts] Только точные имена без поддоменов.
 */
"use strict";

if (typeof importScripts === "function") importScripts("routes.js", "tab-domains.js");

/** Пары регистраций в изолированном контексте и на самой странице. */
const ids = ["region-position", "region-page"];

/** Начало диапазона правил заголовков расширения. */
const ruleId = 1201;

/** Все прежние номера для очистки оставшихся правил при запуске. */
const allRuleIds = Array.from({ length: maxDomains + 1 }, (_, index) => ruleId + index);

/**
 * Составить идентификатор скрипта для группы доменов.
 * @param {string} id Базовое имя.
 * @param {number} index Индекс группы.
 * @returns {string} Идентификатор регистрации.
 */
const scriptId = (id, index) => (index ? id + "-" + index : id);

/** Допустимые имена пакетов при замене регистраций и очистке. */
const managedScript = /^region-(?:position|page)(?:-[0-9]+)?$/;

/** Зарегистрированное имя моста Windows. */
const host = "com.relativeproxy.region";

/** Системный таймер повторного подключения к мосту. */
const retryName = "relative-region-reconnect";

/** Порт действующего сеанса Native Messaging. */
let port;

/** Таймер потери связи при отсутствии подтверждений Desktop. */
let watchdog;

/** Сериализованный снимок, уже переданный на применение. */
let selected;

/** Подтверждённый регион после установки скриптов и правил заголовков. */
let active;

/** Состояние, доступное окну расширения. */
let status = "starting";

/** Признак необходимости очистить ранее изменённые документы. */
let pagesPatched = false;

/** Последняя проверенная таблица назначений Desktop. */
let browserPolicy = null;

/** Номер изменения для отмены устаревших асинхронных действий. */
let generation = 0;

/** Очередь последовательной регистрации и снятия правил Chrome. */
let queue = Promise.resolve();

/**
 * Преобразовать знаки маршрутов Desktop в правила доменов.
 * @param {Object} packet Сообщение Desktop.
 * @param {string} packet.state Режим региона.
 * @param {boolean} packet.defaultProxy Маршрут Chrome по умолчанию.
 * @param {string[]} packet.domains Имена с префиксом направления.
 * @returns {?Object} Область действия или null для всех сайтов.
 */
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

/**
 * Сгруппировать домены так, чтобы точное правило могло отменить родительское.
 * @param {Object} scope Правила региона.
 * @param {boolean} scope.defaultProxy Выбор прокси по умолчанию.
 * @param {Object[]} scope.domains Доменные правила.
 * @param {?string} [scope.lookupHost] Точный хост проверки региона из PAC.
 * @returns {RegionGroup[]} Группы включений с прямыми исключениями.
 */
function scopeFor({ defaultProxy, domains, lookupHost }) {
  if (typeof defaultProxy !== "boolean" || !domains.length || domains.length > maxDomains)
    throw Error("Scope");
  const names = new Set();
  for (const { name, proxy } of domains) {
    if (typeof name !== "string" || typeof proxy !== "boolean") throw Error("Policy");
    if (names.has(name) || !validDnsName(name, true)) throw Error("Domain");
    names.add(name);
  }
  const ordered = [...domains].sort((left, right) => left.name.length - right.name.length);
  const groups = defaultProxy ? [{ include: null, exclude: [] }] : [];
  for (const { name, proxy } of ordered) {
    const current = groups.find((group) => inGroup(group, name));
    if (current && !proxy) current.exclude.push(name);
    if (!current && proxy) groups.push({ include: name, exclude: [] });
  }
  if (!groups.length) throw Error("Empty region scope");
  if (lookupHost && !groups.some((group) => inGroup(group, lookupHost))) {
    groups.push({ hosts: [lookupHost], labels: lookupHost.split(".").length, exclude: [] });
  }
  return groups;
}

/**
 * Проверить принадлежность имени доменной ветви.
 * @param {string} name Проверяемый узел.
 * @param {string} root Корневой домен.
 * @returns {boolean} Признак совпадения домена или поддомена.
 */
const under = (name, root) => name === root || name.endsWith("." + root);

/**
 * Проверить домен с учётом исключений группы.
 * @param {RegionGroup} group Группа доменов.
 * @param {string} name Имя узла.
 * @returns {boolean} Признак применения региона.
 */
function inGroup(group, name) {
  if (group.hosts) return group.hosts.includes(name);
  return (
    (!group.include || under(name, group.include)) &&
    !group.exclude.some((exception) => under(name, exception))
  );
}

/**
 * Определить применимость региона к адресу.
 * @param {?Object} geo Параметры региона.
 * @param {string} url Адрес документа.
 * @returns {boolean} Признак подходящей страницы HTTP или HTTPS.
 */
function usesRegion(geo, url) {
  if (!geo || !url) return false;
  try {
    const parsed = new URL(url);
    const name = parsed.hostname.toLowerCase().replace(/\.$/, "");
    return /^https?:$/.test(parsed.protocol) && geo.groups.some((group) => inGroup(group, name));
  } catch {
    return false;
  }
}

/**
 * Проверить параметры региона и подобрать локаль.
 * @param {Object} packet Географические данные.
 * @param {?Object} scope Ограничения по доменам.
 * @returns {Object} Проверенный регион для регистрации в браузере.
 */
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

/**
 * Собрать одно правило заголовка для области данного выхода.
 * @param {Object} geo Общая область действия и режим обработки нескольких выходов.
 * @param {Object} group Включённые домены, исключения и регион группы при наличии.
 * @param {number} index Номер группы в снимке.
 * @returns {Object} Правило Chrome с областью запросов и языком выбранного выхода.
 */
function languageRule(geo, group, index) {
  const region = group.geo || geo;
  const condition = geo.multi ? { urlFilter: "|http" } : { regexFilter: "^https?://" };
  if (group.hosts) {
    // Имена проверяет Chrome. Выражение проверяет лишь глубину, включая адреса с портом.
    delete condition.urlFilter;
    condition.requestDomains = group.hosts;
    condition.regexFilter = "^https?://(?:[a-z0-9-]+\\.){" + (group.labels - 1) + "}[a-z0-9-]+\\.?(?:[:/]|$)";
  }
  if (group.include) condition.requestDomains = [group.include].flat();
  if (group.exclude.length) condition.excludedRequestDomains = group.exclude;
  condition.resourceTypes = [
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
  ];
  if (geo.multi && group.hosts && !group.geo)
    return { id: ruleId + index, priority: 2, action: { type: "allow" }, condition };
  return {
    id: ruleId + index,
    priority: group.hosts ? 2 : 1,
    action: {
      type: "modifyHeaders",
      requestHeaders: [
        {
          header: "Accept-Language",
          operation: "set",
          value: region.locale + "," + region.language + ";q=0.9",
        },
      ],
    },
    condition,
  };
}

/**
 * Заменить правила заголовка Accept-Language.
 * @param {?Object} geo Регион или null для удаления правил.
 * @returns {Promise<void>} Завершение обновления правил.
 */
// Проверяем оба лимита до регистрации скриптов, чтобы не применять часть таблицы.
async function supportsRules(rules) {
  const api = chrome.declarativeNetRequest;
  if (rules.length > Math.min(5000, api.MAX_NUMBER_OF_SESSION_RULES ?? 5000)) return false;
  const patterns = rules.map((rule) => rule.condition.regexFilter).filter(Boolean);
  if (patterns.length > (api.MAX_NUMBER_OF_REGEX_RULES ?? 1000)) return false;
  if (!api.isRegexSupported) return true;
  const checks = await Promise.all([...new Set(patterns)].map((regex) => api.isRegexSupported({ regex })));
  return checks.every((check) => check.isSupported);
}

async function languageHeader(addRules) {
  const api = chrome.declarativeNetRequest;
  const previous = api.getSessionRules ? await api.getSessionRules() : [];
  const removeRuleIds = [
    ...new Set([
      ...allRuleIds,
      ...previous.map((rule) => rule.id).filter((id) => id >= ruleId && id < ruleId + 5000),
    ]),
  ];
  return api.updateSessionRules({ removeRuleIds, addRules });
}

/**
 * Проверить возможность работы с открытой вкладкой.
 * @param {chrome.tabs.Tab} tab Сведения о вкладке.
 * @returns {boolean} Признак доступной обычной веб-страницы.
 */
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
/**
 * Подготовить регистрации локальных скриптов для каждой группы.
 * @param {Object} geo Проверенные параметры региона.
 * @returns {Object[]} Описания скриптов для двух контекстов страницы.
 */
function scripts(geo) {
  return geo.groups.flatMap((group, index) => {
    if (geo.multi && group.hosts && !group.geo) return [];
    const region = group.geo || geo;
    const common = {
      matches: group.hosts
        ? group.hosts.map((host) => "*://" + host + "/*")
        : group.include
          ? [group.include].flat().map((name) => "*://*." + name + "/*")
          : ["http://*/*", "https://*/*"],
      excludeMatches: group.exclude
        .map((name) => "*://*." + name + "/*")
        .concat((group.exactExclude || []).map((name) => "*://" + name + "/*")),
      runAt: "document_start",
      allFrames: true,
      matchOriginAsFallback: true,
      persistAcrossSessions: false,
    };
    return regionScripts(region).map((script, i) => ({ ...common, id: scriptId(ids[i], index), ...script }));
  });
}

/**
 * Подготовить два скрипта для одного документа независимо от числа совпадающих доменных правил.
 * @param {Object} region Регион разрешённого выхода.
 * @returns {Object[]} Файлы и контексты в порядке установки.
 */
function regionScripts(region) {
  return [
    { world: "ISOLATED", js: ["position.js"] },
    {
      world: "MAIN",
      js: [
        "data/country/" + region.country + ".js",
        "data/zone/" + region.zone.replaceAll("/", "~") + ".js",
        "page-region.js",
      ],
    },
  ];
}

/**
 * Обновить подходящие вкладки независимо друг от друга.
 * @param {?Object} geo Выбранный регион.
 * @param {number} version Номер изменения настроек.
 * @returns {Promise<void>} Завершение попыток обновления.
 */
async function updateOpenTabs(geo, version) {
  const tabs = (await chrome.tabs.query({})).filter(eligible);
  if (version !== generation) return;
  if (!geo) pagesPatched = false;
  await Promise.allSettled(tabs.map((tab) => updateTab(tab, geo, version)));
}

/**
 * Снять прежние настройки и применить регион ко всей вкладке или к отдельным документам.
 * @param {chrome.tabs.Tab} tab Целевая вкладка.
 * @param {?Object} geo Выбранный регион.
 * @param {number} version Номер изменения настроек.
 * @returns {Promise<void>} Завершение обновления вкладки.
 */
async function updateTab(tab, geo, version) {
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
  if (!geo || version !== generation) return;
  if (geo.scoped) await applyDocuments(tab.id, geo, version);
  else await injectRegion(target, geo, version);
}

/**
 * Выбрать регион документа для уже открытой страницы и её запросов геолокации.
 * @param {Object} geo Подтверждённая конфигурация.
 * @param {string} url Адрес или источник документа.
 * @returns {?Object} Регион или null для прямого выхода и недоступных документов.
 */
function documentRegion(geo, url) {
  if (geo.multi) return browserPolicy && desktopRoutes.resolve(browserPolicy, url)?.route.geo;
  return usesRegion(geo, url) ? geo : null;
}

/**
 * Применить настройки к уже открытым документам по их собственным адресам.
 * Идентификатор документа исключает перенос региона на сменившуюся страницу.
 * @param {number} tabId Обычная вкладка.
 * @param {Object} geo Текущий набор правил браузера.
 * @param {number} version Номер изменения настроек.
 * @returns {Promise<void>} Завершение обновления доступных документов.
 */
async function applyDocuments(tabId, geo, version) {
  const documents = await chrome.scripting.executeScript({
    target: { tabId, allFrames: true },
    world: "ISOLATED",
    injectImmediately: true,
    func: () => location.origin,
  });
  const targets = new Map();
  for (const { documentId, result } of documents || []) {
    const region = documentRegion(geo, result);
    if (!documentId || !region) continue;
    if (!targets.has(region)) targets.set(region, []);
    targets.get(region).push(documentId);
  }
  for (const [region, documentIds] of targets) await injectRegion({ tabId, documentIds }, region, version);
}

/**
 * Установить регион только в проверенные документы текущей версии правил.
 * @param {Object} target Вкладка или её документы.
 * @param {Object} region Выбранный регион.
 * @param {number} version Номер изменения настроек.
 * @returns {Promise<void>} Завершение установки либо отмена при смене правил.
 */
async function injectRegion(target, region, version) {
  for (const script of regionScripts(region)) {
    if (version !== generation) return;
    await chrome.scripting.executeScript({
      target,
      world: script.world,
      files: script.js,
      injectImmediately: true,
    });
  }
}

/**
 * Согласовать зарегистрированные скрипты с текущим регионом.
 * @param {?Object} geo Регион или null для снятия регистраций.
 * @returns {Promise<number>} Число прежних регистраций.
 */
async function register(geo) {
  const api = chrome.scripting;
  const existing = (await api.getRegisteredContentScripts({})).filter((script) =>
    managedScript.test(script.id),
  );
  const wanted = geo ? scripts(geo) : [];
  if (
    geo &&
    existing.length === wanted.length &&
    wanted.every((script) => existing.some((registered) => registered.id === script.id))
  ) {
    await api.updateContentScripts(wanted);
  } else {
    if (existing.length) await api.unregisterContentScripts({ ids: existing.map((item) => item.id) });
    if (geo) await api.registerContentScripts(wanted);
  }
  return existing.length;
}

/**
 * Удалить правила и вернуть вкладкам исходные настройки.
 * @param {number} version Номер изменения настроек.
 * @param {boolean} force Принудительно очистить открытые вкладки.
 * @returns {Promise<void>} Завершение удаления правил.
 */
async function restore(version, force) {
  const result = await Promise.allSettled([languageHeader([]), register(null)]);
  if (force || result[1].value || result[1].status === "rejected") pagesPatched = true;
  if (pagesPatched) await updateOpenTabs(null, version).catch(() => {});
  if (result.some((outcome) => outcome.status === "rejected")) throw new Error("Failed to restore");
}

/**
 * Показать состояние на значке расширения.
 * @param {string} next Код состояния.
 */
function show(next) {
  status = next;
  const ok = next === "ready" || next === "proxy";
  const error = ["error", "ruleLimit", "mismatch", "unavailable", "badLogin"].includes(next);
  chrome.action
    .setBadgeBackgroundColor({ color: ok ? "#37E3BE" : error ? "#FFBA75" : "#596980" })
    .catch(() => {});
  chrome.action
    .setBadgeText({ text: ok ? "ON" : error ? "!" : next === "pending" ? "…" : "" })
    .catch(() => {});
}

/**
 * Поставить смену региона в очередь и отменить устаревшие обновления.
 * @param {string} state Новое состояние.
 * @param {?Object} [geo] Проверенные параметры региона.
 */
function select(state, geo = null) {
  const key = JSON.stringify([state, geo]);
  if (selected === key) return;
  selected = key;
  // Координаты запрашиваются у службы при каждом обращении. Для их уточнения
  // не нужно снимать обработчики страницы и прерывать ожидающие запросы геолокации.
  if (
    standalone &&
    state === "ready" &&
    active &&
    geo &&
    active.country === geo.country &&
    active.zone === geo.zone &&
    JSON.stringify(active.groups) === JSON.stringify(geo.groups)
  ) {
    active = geo;
    return;
  }
  // Сразу прекращаем выдачу координат, пока Chrome меняет правила.
  active = null;
  const version = ++generation;
  show(geo ? "pending" : state);
  queue = queue.then(async () => {
    if (version !== generation) return;
    try {
      if (geo) {
        const rules = geo.groups.map((group, index) => languageRule(geo, group, index));
        const allowed = await supportsRules(rules);
        if (version !== generation) return;
        if (!allowed) {
          await restore(version, true);
          if (version === generation) show("ruleLimit");
          return;
        }
        pagesPatched = true;
        await register(geo);
        if (version !== generation) return;
        await languageHeader(rules);
        if (version !== generation) return;
        active = geo;
        show("ready");
        await updateOpenTabs(geo, version).catch(() => {});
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

/** Последнее состояние Desktop для переходов между режимами. */
let desktopState = ["starting", null];

/** Расширение само управляет прокси с разрешения пользователя. */
let standalone = false;

/**
 * Сохранить состояние Desktop и разрешить конфликт режимов.
 * @param {string} next Состояние клиента.
 * @param {?Object} [geo] Данные региона.
 * @param {?Object} [policy] Индекс маршрутов только для Chrome.
 */
function desktopEvent(next, geo = null, policy = null) {
  if (["unlinked", "desktop_off", "offline"].includes(next)) desktopRoutes.clear();
  browserPolicy = policy;
  desktopState = [next, geo];
  if (!standalone) select(next, geo);
  else if (isTunnel()) {
    select("pending");
    solo.desktopStarted();
  }
}

/**
 * Проверить, управляет ли Desktop соединением.
 * @returns {boolean} Признак активного туннеля.
 */
const isTunnel = () => ["pending", "ready", "mismatch", "unavailable", "direct"].includes(desktopState[0]);

/**
 * Разобрать сообщение моста и сбросить недостоверный регион.
 * @param {Object} frame Сообщение или часть снимка состояния Desktop.
 */
function receiveDesktopPacket(frame) {
  let packet;
  try {
    packet = desktopRoutes.assemble(frame);
    if (!packet) return;
    if (packet.browser !== undefined) {
      const policy = desktopRoutes.parse(packet.browser);
      return desktopEvent(policy.state, policy.geo, policy);
    }
  } catch {
    desktopRoutes.clear();
    return desktopEvent(frame?.browser || frame?.batch || frame?.keep ? "unavailable" : "error");
  }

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

/** Новый мост объявляет поддержку перехода отдельно, старые версии только публикуют состояние. */
let canInspect = false;
let canDomains = false;

/** Ровно один ответ для отправившей запрос панели. */
let inspection;

/**
 * Завершить запрос без передачи данных страницы другим обработчикам.
 * @param {string} result Ответ локального клиента.
 * @param {Object[]} [matches] Сервисы из локального каталога в порядке запроса.
 */
function finishInspection(result = "unavailable", matches) {
  if (!inspection) return;
  const { resolve, timer } = inspection;
  inspection = undefined;
  clearTimeout(timer);
  resolve(matches ? { result, matches } : { result });
}

/**
 * Удостовериться, что имя из панели по-прежнему соответствует активной обычной вкладке.
 * @param {string} site Имя хоста, пустая строка только для открытия окна.
 * @param {Object} [query] Проверенный запрос доменов вкладки.
 * @returns {Promise<Object>} Состояние окна или подсказки каталога.
 */
async function openDesktop(site, query = null) {
  const channel = port;
  if (!channel || !canInspect || typeof site !== "string") return { result: "unavailable" };
  if (!query && site !== "") {
    const [tab] = await chrome.tabs.query({ active: true, currentWindow: true });
    if (!eligible(tab) || !tab.url || desktopRoutes.hostname(new URL(tab.url).hostname, true) !== site)
      return { result: "changed" };
  }
  if (channel !== port || !canInspect || (query && !canDomains) || standalone) return { result: "unavailable" };
  if (inspection) return { result: "busy" };
  return new Promise((resolve) => {
    const timer = setTimeout(() => {
      finishInspection();
      // Запоздалое подтверждение не должно завершить новый запрос.
      if (port === channel) {
        port = null;
        canInspect = false;
        channel.disconnect();
        connect();
      }
    }, 14000);
    inspection = { resolve, timer, domains: Boolean(query) };
    try {
      channel.postMessage(query || { inspect: site });
    } catch {
      finishInspection();
    }
  });
}

/** Открыть канал Native Messaging и начать контроль связи. */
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
  canDomains = false;
  canInspect = false;

  /** Перезапустить таймер ожидания следующего сообщения. */
  const restartWatchdog = () => {
    clearTimeout(watchdog);
    watchdog = setTimeout(() => {
      if (port !== channel) return;
      port = null;
      finishInspection();
      canInspect = false;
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
    finishInspection();
    canInspect = false;
    desktopEvent("unlinked");
  });
  channel.onMessage.addListener((packet) => {
    if (port !== channel) return;
    if (packet?.domainResult !== undefined) {
      if (inspection?.domains) {
        const { result, matches } = packet.domainResult || {};
        finishInspection(result || "unavailable", matches);
      }
      return;
    }
    if (packet?.inspectResult !== undefined) {
      if (inspection?.domains) return;
      finishInspection(
        ["opened", "busy"].includes(packet.inspectResult) ? packet.inspectResult : "unavailable",
      );
      return;
    }
    if (packet?.state === "desktop_off" && packet.canInspect === true) {
      canInspect = true;
      canDomains = packet.canDomains === true;
    }
    restartWatchdog();
    receiveDesktopPacket(packet);
  });
}

/**
 * Выбрать координаты прокси для разрешённого адреса.
 * @param {string} url Адрес запрашивающего документа.
 * @returns {?Object} Координаты и точность либо null при недоступности.
 */
function positionFor(url) {
  const secure = /^https:\/\/|^http:\/\/(?:localhost|127\.0\.0\.1|\[::1\])(?::\d+)?\//i.test(url || "");
  if (!secure || !active) return null;
  const region = documentRegion(active, url);
  return region
    ? { latitude: region.latitude, longitude: region.longitude, accuracy: region.accuracy }
    : null;
}

/**
 * Проверить отправителя и направить запрос обработчику.
 * @param {Object} message Запрос расширения.
 * @param {chrome.runtime.MessageSender} sender Источник сообщения.
 * @param {Function} reply Канал ответа.
 * @returns {boolean|undefined} Истина, если ответ придёт асинхронно.
 */
function handleMessage(message, sender, reply) {
  if (sender.id !== chrome.runtime.id) return;
  if (message?.type === "position" && eligible(sender.tab)) {
    reply(positionFor(sender.url));
    return;
  }
  if (sender.url !== chrome.runtime.getURL("popup.html")) return;
  if (message?.type === "tabDomains") {
    tabDomains.request(message).then(reply, () => reply({ result: "unavailable" }));
    return true;
  }
  if (message?.type === "inspect") {
    openDesktop(message.site).then(reply, () => reply({ result: "unavailable" }));
    return true;
  }
  if (message?.type === "solo") {
    solo.request(message).then(reply, (error) =>
      reply({
        error: error?.userMessage || "Не удалось выполнить действие. Проверьте разрешения и повторите.",
      }),
    );
    return true;
  }
  if (message?.type === "retry") connect();
  if (["status", "retry"].includes(message?.type)) {
    const state = popupStatus(message.url);
    reply({ ...state, supportsRuleDrafts: true, canInspect: canInspect && !standalone });
  }
}

/**
 * Подготовить состояние для текущей вкладки.
 * @param {string} [url] Адрес сайта.
 * @returns {Object} Состояние региона или признак прямого подключения.
 */
function popupStatus(url) {
  if (!standalone && browserPolicy) return desktopRoutes.describe(browserPolicy, url, status);
  if (active?.scoped && url && !usesRegion(active, url)) return { status: "bypass" };
  return { status, locale: active?.locale, zone: active?.zone, country: active?.country };
}

chrome.runtime.onMessage.addListener(handleMessage);
chrome.alarms.onAlarm.addListener((alarm) => {
  if (alarm.name === retryName) connect();
});

/**
 * Восстановить связь и назначить периодическое переподключение.
 * @returns {Promise<void>} Завершение настройки таймера.
 */
async function start() {
  connect();
  if (!(await chrome.alarms.get(retryName))) await chrome.alarms.create(retryName, { periodInMinutes: 1 });
}
chrome.runtime.onStartup.addListener(start);
chrome.runtime.onInstalled.addListener(start);
select("starting");
if (typeof importScripts === "function") {
  importScripts("vault.js", "solo.js");
  solo.init();
}
start();
