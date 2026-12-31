// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

/** @file Проверки команд Chrome, сообщений моста и смены региона. */
"use strict";
const vm = require("node:vm");
const fs = require("node:fs");
const path = require("node:path");
const crypto = require("node:crypto");
const { execFileSync } = require("node:child_process");
const { desktopFrames, categoryFrames } = require("./browser-frames");
const test = require("node:test");
const assert = require("node:assert/strict");

/**
 * Прочитать файл клиента.
 * @param {string} file Путь относительно desktop.
 * @returns {string} Содержимое файла.
 */
const read = (file) => fs.readFileSync(path.join(__dirname, "..", file), "utf8");
const manifest = JSON.parse(read("extension/manifest.json"));
const host = JSON.parse(read("bridge/host.json"));
const id = crypto
  .createHash("sha256")
  .update(Buffer.from(manifest.key, "base64"))
  .digest("hex")
  .slice(0, 32)
  .replace(/./g, (digit) => String.fromCharCode(97 + parseInt(digit, 16)));
const base = "chrome-extension://" + id + "/";
const ready = {
  state: "ready",
  country: "NL",
  zone: "Europe/Amsterdam",
  latitude: 52.37,
  longitude: 4.895,
  accuracy: 20000,
};
const jp = {
  state: "ready",
  country: "JP",
  zone: "Asia/Tokyo",
  latitude: 35.67,
  longitude: 139.65,
  accuracy: 35000,
};
const tab = { id: 2, url: "https://site.test/" };

/**
 * Подготовить имитацию события Chrome.
 * @returns {Object} Регистрация и вызов обработчиков.
 */
function event() {
  const handlers = [];
  return {
    /**
     * Зарегистрировать тестовый обработчик.
     * @param {Function} handler Функция подписчика.
     */
    addListener(handler) {
      handlers.push(handler);
    },

    /**
     * Передать событие всем подписчикам.
     * @param {...unknown} args Аргументы события.
     */
    emit(...args) {
      for (const handler of handlers) handler(...args);
    },
  };
}

/**
 * Дождаться завершения очереди фоновых событий.
 * @returns {Promise<void>} Завершение нескольких циклов обработки.
 */
async function settle() {
  for (let index = 0; index < 3; index++) await new Promise((resolve) => setImmediate(resolve));
}

/**
 * Открывать только ожидаемый канал Desktop и сохранять обращения к нему.
 * @param {Object} state Состояние изолированного браузера.
 * @returns {Object} Подмена chrome.runtime.
 */
function bridgeRuntime(state) {
  return {
    id,
    getURL: (url) => base + url,
    onInstalled: event(),
    onStartup: event(),
    onMessage: event(),

    /**
     * Открыть подмену канала Desktop.
     * @param {string} name Зарегистрированное имя моста.
     * @returns {Object} Порт тестового клиента.
     */
    connectNative(name) {
      assert.equal(name, host.name);
      const port = {
        onMessage: event(),
        onDisconnect: event(),

        /** Сообщить о закрытии порта. */
        disconnect() {
          port.onDisconnect.emit();
        },
      };
      state.connections.push(port);
      return port;
    },
  };
}

/**
 * Запомнить расписание повторного подключения.
 * @param {Object} state Состояние изолированного браузера.
 * @returns {Object} Подмена chrome.alarms.
 */
function bridgeAlarms(state) {
  return {
    onAlarm: event(),

    /**
     * Получить тестовое расписание.
     * @returns {Promise<Object>} Параметры таймера.
     */
    async get() {
      return state.alarm;
    },

    /**
     * Запомнить расписание подключения.
     * @param {string} name Имя таймера.
     * @param {Object} opt Настройки таймера.
     * @returns {Promise<void>} Завершение записи.
     */
    async create(name, opt) {
      state.alarm = { name, ...opt };
    },
  };
}

/**
 * Запомнить изменения значка расширения.
 * @param {Object} state Состояние изолированного браузера.
 * @returns {Object} Подмена chrome.action.
 */
function bridgeAction(state) {
  return {
    /**
     * Запомнить подпись значка.
     * @param {Object} arg Новая подпись.
     * @returns {Promise<void>} Завершение обновления.
     */
    async setBadgeText(arg) {
      state.badge = arg.text;
    },

    /**
     * Принять запрос изменения цвета значка.
     * @returns {Promise<void>} Завершение обработки.
     */
    async setBadgeBackgroundColor() {},
  };
}

/**
 * Проверить обновление и возможность отказа правил заголовков.
 * @param {Object} state Состояние изолированного браузера.
 * @returns {Object} Подмена chrome.declarativeNetRequest.
 */
function headerRules(state) {
  return {
    /**
     * Проверить замену правил сессии.
     * @param {Object} arg Наборы удаляемых и новых правил.
     * @returns {Promise<void>} Завершение замены.
     */
    async updateSessionRules(arg) {
      assert.equal(arg.removeRuleIds[0], 1201);
      assert.equal(arg.removeRuleIds.length, 129);
      if (state.rejectHeader && arg.addRules.length) throw Error("Rejected");
      state.rules = structuredClone(arg.addRules);
    },
  };
}

/**
 * Запомнить регистрации и вызовы скриптов для проверки смены региона.
 * @param {Object} state Состояние изолированного браузера.
 * @returns {Object} Подмена chrome.scripting.
 */
function bridgeScripting(state) {
  return {
    /**
     * Выбрать зарегистрированные скрипты.
     * @param {Object} filter Запрошенные идентификаторы.
     * @returns {Promise<Object[]>} Активные регистрации.
     */
    async getRegisteredContentScripts(filter) {
      assert.deepEqual(Object.keys(filter), []);
      return state.scripts;
    },

    /**
     * Снять тестовые регистрации.
     * @param {Object} filter Идентификаторы скриптов.
     * @returns {Promise<void>} Завершение операции.
     */
    async unregisterContentScripts({ ids }) {
      state.scripts = state.scripts.filter((script) => !ids.includes(script.id));
    },

    /**
     * Добавить скрипты в тестовый браузер.
     * @param {Object[]} items Регистрации.
     * @returns {Promise<void>} Завершение регистрации.
     */
    async registerContentScripts(items) {
      assert.equal(state.scripts.length, 0);
      state.registered++;
      for (const script of items) for (const file of script.js) read("extension/" + file);
      if (state.block) await state.block;
      state.scripts = structuredClone(items);
    },

    /**
     * Заменить настройки тестовых скриптов.
     * @param {Object[]} items Новые регистрации.
     * @returns {Promise<void>} Завершение обновления.
     */
    async updateContentScripts(items) {
      state.registered++;
      state.scripts = structuredClone(items);
    },

    /**
     * Запомнить запрос на применение скрипта.
     * @param {Object} call Параметры выполнения.
     * @returns {Promise<void>} Завершение обработки.
     */
    async executeScript(call) {
      state.calls.push(call);
    },
  };
}

/**
 * Предоставить доступные и исключённые вкладки для проверки области применения.
 * @returns {Object} Подмена chrome.tabs.
 */
function bridgeTabs() {
  return {
    /**
     * Получить вкладки тестового окна.
     * @returns {Promise<Object[]>} Открытые вкладки.
     */
    async query() {
      return [
        tab,
        { ...tab, id: 4, incognito: true },
        { ...tab, id: 5, discarded: true },
        { id: 6, url: "chrome://settings/" },
        { id: 7, url: "https://chromewebstore.google.com/detail/test" },
      ];
    },
  };
}

/**
 * Загрузить реальные обработчики расширения с управляемыми таймерами.
 * @param {Object} chrome Изолированные API браузера.
 * @param {Object} state Состояние для проверки повторных запусков и обрывов.
 */
function runBridge(chrome, state) {
  let timer = 0;
  vm.runInNewContext(
    ["routes.js", "tab-domains.js", "worker.js"].map((file) => read("extension/" + file)).join("\n"),
    {
      chrome,
      URL,
      atob,
      TextDecoder,

      /**
       * Зарегистрировать управляемый таймер.
       * @param {Function} fn Обработчик.
       * @param {number} ms Задержка в миллисекундах.
       * @returns {number} Номер таймера.
       */
      setTimeout(fn, ms) {
        state.timers.set(++timer, { fn, ms });
        return timer;
      },

      /**
       * Удалить таймер по номеру.
       * @param {number} timerId Номер таймера.
       */
      clearTimeout(timerId) {
        state.timers.delete(timerId);
      },
    },
    { timeout: 3000 },
  );
}

/**
 * Создать изолированный фоновый обработчик расширения.
 * @param {boolean} [stale=false] Оставить регистрации от прошлого запуска.
 * @returns {Object} Состояние и команды тестового браузера.
 */
function worker(stale = false) {
  const state = {
    scripts: stale ? [{ id: "region-position" }, { id: "region-page" }] : [],
    rules: stale ? [{}] : [],
    calls: [],
    connections: [],
    registered: 0,
    badge: "",
    alarm: null,
    timers: new Map(),
  };
  const chrome = {
    runtime: bridgeRuntime(state),
    alarms: bridgeAlarms(state),
    action: bridgeAction(state),
    declarativeNetRequest: headerRules(state),
    scripting: bridgeScripting(state),
    tabs: bridgeTabs(),
  };
  runBridge(chrome, state);

  /**
   * Передать обработчику сообщение тестовой вкладки.
   * @param {string} type Тип сообщения.
   * @param {Object} [sender] Параметры отправителя.
   * @param {string} [url] Адрес документа.
   * @returns {unknown} Синхронный ответ.
   */
  function send(type, sender = {}, url) {
    let output;
    chrome.runtime.onMessage.emit(
      { type, url },
      { url: base + "popup.html", id, ...sender },
      (reply) => (output = structuredClone(reply)),
    );
    return output;
  }
  return Object.assign(state, {
    chrome,
    send,
    status: () => send("status"),
    position: (extra = {}) => send("position", { tab, url: tab.url, ...extra }),
    frame: (message) => state.connections.at(-1).onMessage.emit(message),
  });
}

test("Manifest, host, relay and compiled extension origin agree. Required proxy permission and optional standalone controls are separated", () => {
  assert.deepEqual(host.allowed_origins, [base]);
  assert.ok(read("src/Infrastructure/Chrome/RegionWire.cs").includes(base));
  assert.ok(read("src/Infrastructure/Chrome/RegionWire.cs").includes(host.name));
  assert.equal(host.type, "stdio");
  assert.equal(host.path, "RelativeProxy.RegionHost.exe");
  assert.deepEqual(manifest.permissions, [
    "nativeMessaging",
    "scripting",
    "declarativeNetRequestWithHostAccess",
    "alarms",
    "storage",
    "proxy",
  ]);
  assert.deepEqual(manifest.optional_permissions, ["privacy", "webRequest", "webRequestAuthProvider"]);
  assert.equal(manifest.incognito, "not_allowed");
  assert.match(manifest.content_security_policy.extension_pages, /connect-src https:\/\/get\.geojs\.io;/);
  for (const name of ["worker", "routes", "popup", "page-region", "position"])
    assert.doesNotMatch(
      read("extension/" + name + ".js"),
      /chrome\.proxy\b|connectNative\(.*\)\.postMessage|XMLHttpRequest|\bfetch\s*\(/,
    );
});

test("Fresh startup clears abandoned session rules and reloads no websites", async () => {
  const client = worker(true);
  await settle();
  assert.equal(client.scripts.length + client.rules.length, 0);
  assert.deepEqual(
    client.calls.map((call) => call.world),
    ["MAIN", "ISOLATED"],
  );
  assert.ok(client.calls.every((call) => call.func && call.target.tabId === 2));
  client.chrome.runtime.onStartup.emit();
  client.chrome.runtime.onInstalled.emit();
  assert.equal(client.connections.length, 1);
  assert.equal(client.alarm.periodInMinutes, 1);
});

test("Ready, heartbeat, changed exit, offline and permission isolation", async () => {
  const client = worker();
  await settle();
  client.frame({ state: "pending" });
  await settle();
  assert.equal(client.position(), null);
  client.frame(ready);
  await settle();
  assert.deepEqual(client.status(), {
    status: "ready",
    supportsRuleDrafts: true,
    canInspect: false,
    country: "NL",
    locale: "nl-NL",
    zone: "Europe/Amsterdam",
  });
  assert.deepEqual(client.position(), { latitude: 52.37, longitude: 4.895, accuracy: 20000 });
  assert.equal(client.position({ id: "untrusted" }), undefined);
  assert.equal(client.position({ url: "http://site.test/" }), null);
  assert.equal(client.position({ tab: { ...tab, incognito: true } }), undefined);
  assert.equal(client.send("status", { tab, url: tab.url }), undefined);
  assert.equal(client.badge, "ON");
  assert.equal(client.rules[0].action.requestHeaders[0].value, "nl-NL,nl;q=0.9");
  assert.ok(
    client.scripts.every(
      (script) => !script.persistAcrossSessions && script.allFrames && script.runAt === "document_start",
    ),
  );
  assert.deepEqual(client.scripts[1].js, [
    "data/country/NL.js",
    "data/zone/Europe~Amsterdam.js",
    "page-region.js",
  ]);
  assert.deepEqual(
    client.calls.map((call) => call.world),
    ["ISOLATED", "MAIN"],
  );
  assert.ok(client.calls.every((call) => call.target.tabId === 2));
  for (let index = 0; index < 10; index++) client.frame({ ...ready });
  await settle();
  assert.equal(client.registered, 1);
  client.frame(jp);
  assert.equal(client.position(), null);
  await settle();
  assert.equal(client.status().locale, "ja-JP");
  assert.equal(client.position().latitude, jp.latitude);
  assert.equal(client.registered, 2);
  client.frame({ state: "offline" });
  assert.equal(client.position(), null);
  await settle();
  assert.equal(client.badge, "");
  assert.equal(client.rules.length + client.scripts.length, 0);
  assert.ok(client.calls.slice(-2).every((call) => typeof call.func === "function"));
});

test("Reset on loss of trust or on a malformed packet", async () => {
  const client = worker();
  await settle();
  for (const packet of [
    null,
    {},
    { state: "offline" },
    { state: "mismatch" },
    { state: "desktop_off" },
    { state: "pending" },
    { state: "unavailable" },
    ...[
      { country: "nl" },
      { country: "XX" },
      { zone: "UTC/../../../" },
      { zone: "Mars/Moon" },
      { accuracy: Infinity },
      { latitude: "52" },
      { longitude: -181 },
      { latitude: 91 },
      { accuracy: 0 },
    ].map((changes) => ({ ...ready, ...changes })),
  ]) {
    client.frame(ready);
    await settle();
    assert.equal(client.badge, "ON");
    client.frame(packet);
    await settle();
    assert.equal(client.position(), null);
    assert.equal(client.scripts.length + client.rules.length, 0);
    assert.notEqual(client.status().status, "ready");
  }
});

test("Disconnect, alarm, manual retry, heartbeat expiry and stale native port", async () => {
  const client = worker();
  await settle();
  const old = client.connections[0];
  client.frame(ready);
  await settle();
  old.disconnect();
  await settle();
  assert.equal(client.status().status, "unlinked");
  assert.equal(client.rules.length + client.scripts.length, 0);
  client.send("retry", { url: tab.url, tab });
  assert.equal(client.connections.length, 1);
  client.send("retry");
  assert.equal(client.connections.length, 2);
  old.onMessage.emit(ready);
  await settle();
  assert.equal(client.position(), null);
  client.frame(jp);
  await settle();
  assert.equal(client.status().country, "JP");
  assert.equal(client.timers.size, 1);
  const timeout = [...client.timers.values()][0];
  assert.ok(timeout.ms <= 20000);
  timeout.fn();
  await settle();
  assert.equal(client.connections.length, 3);
  assert.equal(client.rules.length + client.scripts.length, 0);
  client.connections.at(-1).disconnect();
  client.chrome.alarms.onAlarm.emit(client.alarm);
  assert.equal(client.connections.length, 4);
});

test("No partial application after rejection of the HTTP header rule", async () => {
  const client = worker();
  await settle();
  client.rejectHeader = true;
  client.frame(ready);
  await settle();
  assert.equal(client.status().status, "error");
  assert.equal(client.rules.length + client.scripts.length, 0);
  assert.equal(client.position(), null);
  client.rejectHeader = false;
  client.frame(ready);
  await settle();
  assert.equal(client.status().status, "ready");
});

test("A disconnect wins over a delayed Chrome registration and rapid state changes", async () => {
  const client = worker();
  await settle();
  let resolve;
  client.block = new Promise((release) => (resolve = release));
  client.frame(ready);
  await settle();
  client.frame(jp);
  client.frame({ state: "offline" });
  resolve();
  await settle();
  assert.equal(client.status().status, "offline");
  assert.equal(client.position(), null);
  assert.equal(client.rules.length + client.scripts.length, 0);
  assert.ok(!client.calls.some((call) => call.files));
});

test(
  "Real serialized desktop sample reaches the background worker",
  { skip: !process.env.REGION_TEST_DLL },
  async () => {
    const bytes = execFileSync("dotnet", [process.env.REGION_TEST_DLL, "--region-frame"]);
    assert.equal(bytes.readUInt32LE(0), bytes.length - 4);
    const frame = JSON.parse(bytes.subarray(4).toString("utf8"));
    assert.deepEqual(frame, ready);
    const client = worker();
    await settle();
    client.frame(frame);
    await settle();
    assert.equal(client.status().locale, "nl-NL");
    assert.equal(client.position().accuracy, 20000);
  },
);

/**
 * Построить элементы панели из тех же идентификаторов, которые использует расширение.
 * @returns {Object} Элементы с обработчиками нажатия и свойствами для вывода состояния.
 */
function popupElements() {
  const html = read("extension/popup.html");
  const elements = Object.fromEntries(
    [...html.matchAll(/id="(\w+)"/g)].map(([, name]) => [
      name,
      {
        dataset: {},
        style: {},
        parentElement: {},
        querySelector: () => ({}),
        showModal() {
          this.open = true;
        },
        close() {
          this.open = false;
        },

        /**
         * Сохранить обработчик тестового элемента.
         * @param {string} type Имя события.
         * @param {Function} fn Обработчик.
         */
        addEventListener(type, fn) {
          this[type] = fn;
        },
      },
    ]),
  );
  return elements;
}

/**
 * Воспроизвести ответы Chrome и дать тесту управлять временем обновления панели.
 * @returns {Promise<Object>} Панель с подменяемым ответом на периодический опрос.
 */
async function openPopup() {
  const elements = popupElements();
  const document = { body: {}, getElementById: (name) => elements[name], querySelectorAll: () => [] };
  let tick;
  let count = 0;
  let response = { status: "ready", locale: "nl-NL", zone: "Europe/Amsterdam", country: "NL" };
  const chrome = {
    runtime: {
      /**
       * Получить заданный ответ фонового процесса.
       * @returns {Promise<Object>} Состояние региона.
       */
      async sendMessage() {
        return response;
      },
    },
    tabs: {
      /**
       * Вернуть активную тестовую вкладку.
       * @returns {Promise<Object[]>} Список вкладок.
       */
      async query() {
        return [tab];
      },
    },
    scripting: {
      /**
       * Проверить аргументы запроса страницы.
       * @param {Object} call Параметры выполнения.
       * @returns {Promise<Object[]>} Смоделированный результат сравнения.
       */
      async executeScript({ target, args, world, func }) {
        assert.equal(target.tabId, 2);
        assert.equal(world, "MAIN");
        assert.equal(args, undefined);
        assert.doesNotMatch(func.toString(), /document|location|cookie|fetch/);
        return [{ result: ["nl-NL", ++count === 1 ? "Europe/Amsterdam" : "Asia/Tokyo"] }];
      },
    },
  };
  const context = {
    chrome,
    document,
    URL,
    /**
     * Сохранить обработчик без реального таймера.
     * @param {Function} callback Периодическое обновление состояния.
     */
    setInterval(callback) {
      tick = callback;
    },
  };
  vm.runInNewContext(read("extension/routes.js") + "\n" + read("extension/popup.js"), context);
  await settle();
  return {
    elements,
    chrome,
    updateMode: context.updateMode,
    inspections: () => count,
    /**
     * Передать новое состояние через зарегистрированный обработчик.
     * @param {Object} state Ответ фонового процесса.
     * @returns {Promise<void>} Отрисовка нового состояния.
     */
    async update(state) {
      response = state;
      await tick();
    },
  };
}

test("Solo popup predicts the PAC host override before activation and after a region change", async () => {
  const { elements, chrome, update, updateMode } = await openPopup();
  const rules = { defaultProxy: false, items: [{ kind: "domain", name: "geojs.io", proxy: false }] };
  let host = "GET.GEOJS.IO.";
  chrome.tabs.query = async () => [{ id: 2, url: "https://" + host + "/private" }];
  for (const enabled of [false, true]) {
    const config = { mode: "solo", enabled, profiles: [{ name: "Test" }], active: 0, rules };
    updateMode({ ...config, autoRegion: true });
    await update({ status: enabled ? "ready" : "standby" });
    assert.equal(elements.kindLabel.textContent, "Прокси · Test");
    assert.match(elements.ruleReason.textContent, /GeoJS/);
    host = "child.get.geojs.io";
    await update({ status: enabled ? "bypass" : "standby" });
    assert.equal(elements.kindLabel.textContent, "Напрямую");
    assert.match(elements.ruleReason.textContent, /geojs\.io/);
    host = "get.geojs.io";
    updateMode({ ...config, autoRegion: false });
    await update({ status: enabled ? "proxy" : "standby" });
    assert.equal(elements.kindLabel.textContent, "Напрямую");
    if (enabled) assert.equal(elements.title.textContent, "Напрямую");
  }
});

test("A newly unpacked popup detects an old worker without depending on the Desktop version", async () => {
  const { elements, update } = await openPopup();
  assert.equal(elements.reloadHint.hidden, false);
  await update({ status: "unlinked", supportsRuleDrafts: true, canInspect: false });
  assert.equal(elements.reloadHint.hidden, true);
  assert.equal(elements.retry.hidden, false);
  await update({ status: "standby" });
  assert.equal(elements.reloadHint.hidden, false);
});

test("Popup checks actual tab language and timezone only on demand and handles restricted tabs", async () => {
  const { elements, chrome, inspections } = await openPopup();
  assert.equal(elements.country.textContent, "Нидерланды");
  assert.equal(elements.flag.style.backgroundPosition, "44% 52%");
  assert.equal(elements.actions.hidden, false);
  assert.equal(inspections(), 0);
  await elements.check.click();
  assert.equal(elements.result.dataset.ok, "true");
  assert.equal(elements.tabPanel.open, true);
  assert.match(elements.localeActual.textContent, /nl-NL/);
  assert.match(elements.zoneExpected.textContent, /Europe\/Amsterdam/);
  await elements.check.click();
  assert.match(elements.zoneActual.textContent, /Asia\/Tokyo/);
  assert.equal(elements.zoneActual.dataset.ok, "false");
  assert.equal(elements.result.dataset.ok, "false");
  assert.match(elements.result.textContent, /пояс отличается/);
  chrome.tabs.query = async () => [{ id: 123, url: "chrome://settings/" }];
  await elements.check.click();
  assert.equal(inspections(), 2);
  assert.match(elements.result.textContent, /Нет доступа/);
});

test("Popup skips a delayed tab inspection after the exit has been turned off", async () => {
  const { elements, chrome, inspections, update } = await openPopup();
  let resolveQuery;
  const delayed = new Promise((resolve) => {
    resolveQuery = resolve;
  });
  chrome.tabs.query = () => delayed;
  const inspection = elements.check.click();
  chrome.tabs.query = async () => [tab];
  await update({ status: "offline" });
  resolveQuery([tab]);
  await inspection;
  assert.equal(inspections(), 0);
  assert.equal(elements.result.hidden, true);
  assert.equal(elements.actions.hidden, true);
});

test("Popup clears language, flags and route when the region changes or Desktop disconnects", async () => {
  const { elements, update } = await openPopup();
  await elements.check.click();
  await update({ status: "ready", locale: "ja-JP", zone: "Asia/Tokyo", country: "JP" });
  assert.equal(elements.country.textContent, "Япония");
  assert.equal(elements.flag.style.backgroundPosition, "60% 36%");
  await update({ status: "offline" });
  assert.equal(elements.region.hidden, true);
  assert.equal(elements.country.textContent, "");
  assert.equal(elements.flag.style.backgroundPosition, "");
  assert.equal(elements.actions.hidden, true);
  assert.equal(elements.result.hidden, true);
  assert.equal(elements.result.textContent, "");
  assert.equal(elements.localeActual.textContent, "");
  assert.equal(elements.zoneActual.textContent, "");
  assert.equal(elements.flag.hidden, true);
  await update({
    status: "pending",
    expected: "Видео · VPN",
    exitCountry: "FI",
    reason: "Обновляем параметры региона.",
  });
  assert.equal(elements.title.textContent, "Финляндия");
  assert.equal(elements.region.hidden, true);
  assert.equal(elements.expected.textContent, "Видео · VPN");
  assert.equal(elements.country.textContent, "");
  await update({ status: "unlinked" });
  assert.equal(elements.flag.hidden, true);
  assert.equal(elements.retry.hidden, false);
  assert.equal(elements.expected.textContent, "");
  assert.equal(elements.projection.hidden, true);
});

test("Mixed Chrome routing scopes headers, page scripts, coordinates and popup to the same domains", async () => {
  const client = worker();
  await settle();
  const scoped = {
    ...ready,
    state: "scoped",
    defaultProxy: true,
    domains: ["+inside.direct.test", "-direct.test", "-out.inside.direct.test"],
  };
  client.frame(scoped);
  await settle();
  assert.equal(client.badge, "ON");
  assert.equal(client.rules.length, 2);
  assert.equal(client.scripts.length, 4);
  assert.deepEqual(client.scripts[0].excludeMatches, ["*://*.direct.test/*"]);
  assert.deepEqual(client.rules[1].condition.requestDomains, ["inside.direct.test"]);
  assert.deepEqual(client.rules[1].condition.excludedRequestDomains, ["out.inside.direct.test"]);
  assert.ok(client.calls.every((call) => !call.files));
  for (const [site, enabled] of [
    ["direct.test", false],
    ["x.direct.test", false],
    ["notdirect.test", true],
    ["inside.direct.test", true],
    ["a.inside.direct.test", true],
    ["out.inside.direct.test", false],
  ]) {
    const url = "https://" + site + "/";
    assert.equal(Boolean(client.position({ url })), enabled);
    assert.equal(client.send("status", {}, url).status, enabled ? "ready" : "bypass");
  }
  client.frame({ ...scoped, defaultProxy: false, domains: ["+work.test", "-cdn.work.test"] });
  await settle();
  assert.equal(client.rules.length, 1);
  assert.equal(client.scripts.length, 2);
  assert.deepEqual(client.scripts[1].matches, ["*://*.work.test/*"]);
  assert.equal(client.position(), null);
  client.frame({ state: "direct" });
  await settle();
  assert.equal(client.status().status, "direct");
  assert.equal(client.scripts.length + client.rules.length, 0);
  for (const name of [
    "*.test",
    "-*.test",
    "+bad/path.test",
    "-127.0.0.1",
    "+a..test",
    "+a b.test",
    "+x://test.org",
  ]) {
    client.frame({ ...scoped, domains: [name] });
    await settle();
    assert.equal(client.status().status, "error");
    assert.equal(client.scripts.length + client.rules.length, 0);
  }
  client.frame(ready);
  await settle();
  assert.ok(client.position());
});

test("A malformed desktop scope cannot become a global region", async () => {
  const client = worker();
  await settle();
  for (const domains of [
    [],
    null,
    "example.org",
    [42],
    ["+example.org", "-example.org"],
    Array.from({ length: 129 }, (_, index) => "+" + index + ".example.org"),
  ]) {
    client.frame(ready);
    await settle();
    client.frame({ ...ready, state: "scoped", defaultProxy: true, domains });
    await settle();
    assert.equal(client.status().status, "error");
    assert.equal(client.position(), null);
    assert.equal(client.scripts.length + client.rules.length, 0);
  }
});

test(
  "Desktop to Chrome scope keeps nested domain priorities",
  { skip: !process.env.REGION_TEST_DLL },
  async () => {
    const bytes = execFileSync("dotnet", [process.env.REGION_TEST_DLL, "--scoped-frame"]);
    assert.equal(bytes.readUInt32LE(0), bytes.length - 4);
    const frame = JSON.parse(bytes.subarray(4).toString("utf8"));
    assert.equal(frame.state, "scoped");
    assert.doesNotMatch(JSON.stringify(frame), /\.exe|203\.0\./);
    const client = worker();
    await settle();
    client.frame(frame);
    await settle();
    for (const [name, route] of [
      ["other.test", "ready"],
      ["files.example.test", "bypass"],
      ["cdn.secure.files.example.test", "ready"],
      ["local.test", "bypass"],
    ])
      assert.equal(client.send("status", {}, "https://" + name + "/").status, route);
    client.connections[0].disconnect();
    await settle();
    assert.equal(client.rules.length + client.scripts.length, 0);
  },
);

/** Создать набор из двух подтверждённых регионов с вложенными прямыми и закрытыми сайтами. */
function sharedBrowserFrame() {
  return {
    state: "pending",
    browser: {
      version: 2,
      basis: "default",
      routes: [
        { name: "Остальной трафик", kind: "direct" },
        { name: "Видео", kind: "vpn", country: "NL", region: ready },
        { name: "Работа", kind: "proxy", country: "JP", region: jp },
        { name: "Остановлено", kind: "blocked" },
      ],
      domains: [
        ["video.org", 1, "YouTube"],
        ["files.video.org", 0, ""],
        ["private.files.video.org", 2, ""],
        ["work.org", 2, "ChatGPT"],
        ["closed.work.org", 3, ""],
        ["cdn.video.org", 1, "YouTube"],
      ],
    },
  };
}

test("Badge keys are optional and isolated from website and region data", async () => {
  const client = worker();
  await settle();
  const packet = sharedBrowserFrame();
  const badge = { key: "A".repeat(32), icon: "sparkles", color: "violet" };
  packet.browser.routes[1].badge = { ...badge, path: "untrusted", css: "ignored" };
  client.frame(packet);
  await settle();
  const status = () => client.send("status", {}, "https://video.org/");
  assert.deepEqual({ ...status().badge }, badge);
  assert.equal(status().country, "NL");
  assert.equal(client.send("status", {}, "https://work.org/").badge, undefined);
  packet.browser.routes[1].badge.icon = "url(http://example.org)";
  client.frame(packet);
  await settle();
  assert.equal(status().badge, undefined);
  assert.equal(status().country, "NL");
});

test("Built-in group styles, independent choices and standalone domain lists", async () => {
  const { icons, colors, resolve, desktopGroup, soloGroup } = await import("../extension/group-style.mjs");
  const presets = JSON.parse(read("extension/appearance/group-styles.json"));
  assert.equal(icons.size, 64);
  assert.equal(colors.size, 12);
  for (const style of [presets.rest, presets.fallback, ...presets.rules]) {
    assert.ok(icons.has(style.icon));
    assert.ok(colors.has(style.color));
  }
  for (const key of ["words", "items"]) {
    const keys = presets.rules.flatMap((rule) => rule[key]);
    assert.equal(new Set(keys).size, keys.length, "Однозначные соответствия для " + key);
  }
  for (const item of icons.values()) assert.match(item.path, /^M[0-9a-zA-Z. -]+$/);
  for (const item of colors.values()) assert.match(item.hex, /^#[0-9A-F]{6}$/);
  const auto = (group, badge) => desktopGroup({ group, badge }).auto;
  assert.deepEqual(auto("Нейросети"), { icon: "sparkles", color: "violet" });
  assert.equal(auto("Запрещённые соцсети").icon, "users");
  assert.equal(auto("mailbox").icon, "layers");
  assert.deepEqual(auto("Видео", { icon: "future", color: "mint" }), { icon: "circle-play", color: "mint" });
  assert.deepEqual(resolve({ icon: "rocket" }, auto("Видео")), { icon: "rocket", color: "red" });
  const policy = { domains: [
    { name: "m.youtube.com", proxy: true }, { name: "twitch.tv", proxy: true },
    { name: "instagram.com", proxy: true }, { name: "telegram.org", proxy: false },
  ] };
  const solo = (proxy, explicit = true) => soloGroup({ proxy, explicit }, policy).auto.icon;
  assert.equal(solo(true), "circle-play");
  assert.equal(solo(false), "messages-square");
  assert.equal(solo(true, false), "globe");
  policy.domains[0].name = "notyoutube.com";
  assert.equal(solo(true), "layers");
});

test("Browser projection maps each document to its own region and keeps exceptions direct", async () => {
  const client = worker();
  await settle();
  client.chrome.scripting.executeScript = async (call) => {
    client.calls.push(call);
    if (call.func && call.func.toString().includes("location.origin"))
      return [
        { documentId: "media", result: "https://cdn.video.org" },
        { documentId: "office", result: "https://work.org" },
        { documentId: "direct", result: "https://files.video.org" },
      ];
  };
  client.frame(sharedBrowserFrame());
  await settle();
  const status = (host) => client.send("status", {}, "https://" + host + "/");
  assert.equal(status("cdn.video.org").country, "NL");
  assert.equal(status("work.org").country, "JP");
  assert.equal(status("files.video.org").status, "bypass");
  assert.equal(status("x.private.files.video.org").zone, "Asia/Tokyo");
  assert.equal(status("notvideo.org").status, "bypass");
  assert.equal(status("closed.work.org").status, "blocked");
  assert.match(status("work.org").reason, /ChatGPT/);
  assert.match(status("files.video.org").reason, /Ручное/);
  assert.match(status("work.org").expected, /Работа.*Прокси/);
  assert.equal(client.send("status", {}, "chrome://flags/").status, "internal");
  assert.equal(client.position({ url: "https://private.files.video.org/" }).latitude, jp.latitude);
  assert.equal(client.position({ url: "https://video.org/" }).latitude, ready.latitude);
  assert.equal(client.position({ url: "https://files.video.org/" }), null);
  const files = client.calls.filter((call) => call.files);
  assert.ok(
    files.some(
      (call) => call.target.documentIds.includes("office") && call.files.includes("data/country/JP.js"),
    ),
  );
  assert.ok(
    files.some(
      (call) => call.target.documentIds.includes("media") && call.files.includes("data/country/NL.js"),
    ),
  );
  assert.ok(files.every((call) => !call.target.documentIds.includes("direct")));
  const video = client.rules.find((rule) => rule.condition.requestDomains?.includes("video.org"));
  assert.deepEqual(video.condition.excludedRequestDomains, ["files.video.org"]);
  assert.match(video.action.requestHeaders[0].value, /^nl-NL/);
  const count = client.registered;
  client.frame(sharedBrowserFrame());
  await settle();
  assert.equal(client.registered, count);
});

test("A blocked server, changed country or broken bridge immediately revokes stale coordinates", async () => {
  const client = worker();
  await settle();
  const video = "https://cdn.video.org/";
  const office = "https://work.org/";
  const packet = sharedBrowserFrame();
  client.frame(packet);
  await settle();
  packet.browser.routes[1] = { name: "Видео", kind: "blocked" };
  client.frame(packet);
  assert.equal(client.position({ url: video }), null);
  await settle();
  assert.equal(client.send("status", {}, video).status, "blocked");
  assert.equal(client.position({ url: office }).longitude, jp.longitude);
  packet.browser.routes[1] = { name: "Видео", kind: "vpn", country: "NL", region: { state: "mismatch" } };
  client.frame(packet);
  await settle();
  assert.equal(client.send("status", {}, video).status, "mismatch");
  assert.equal(client.position({ url: office }).longitude, jp.longitude);
  packet.browser.routes[1] = { name: "Видео", kind: "vpn", region: jp };
  client.frame(packet);
  await settle();
  assert.equal(client.send("status", {}, video).country, "JP");
  client.connections.at(-1).disconnect();
  assert.equal(client.position({ url: video }), null);
  await settle();
  assert.equal(client.send("status", {}, video).status, "unlinked");
  assert.equal(client.scripts.length + client.rules.length, 0);
});

test("Invalid browser rules cannot fall back to a ready global region", async () => {
  const client = worker();
  await settle();
  for (const change of [
    (policy) => (policy.version = 9),
    (policy) => policy.domains.push(["video.org", 1, ""]),
    (policy) => policy.domains.push(["*.user.test", 1, ""]),
    (policy) => policy.domains.push(["test.org", 42, ""]),
    (policy) => (policy.routes[0].region = ready),
    (policy) => (policy.routes[1].country = "JP"),
    (policy) => (policy.routes[1].name = "bad\nname"),
    (policy) => (policy.basis = "always"),
  ]) {
    client.frame(ready);
    await settle();
    const frame = sharedBrowserFrame();
    change(frame.browser);
    client.frame({ ...ready, browser: frame.browser });
    await settle();
    assert.equal(client.position(), null);
    assert.equal(client.rules.length + client.scripts.length, 0);
    assert.equal(client.status().status, "unavailable");
  }
});

test(
  "Only validated .NET snapshots reach the browser, including chunk boundaries",
  { skip: !process.env.REGION_TEST_DLL },
  async () => {
    for (const large of [false, true]) {
      const client = worker();
      await settle();
      const frames = desktopFrames(large);
      if (large) {
        client.frame(frames[1]);
        await settle();
        assert.equal(client.status().status, "unavailable");
      }
      for (const frame of frames.slice(0, -1)) {
        client.frame(frame);
        await settle();
        assert.equal(client.position({ url: "https://youtube.com" }), null);
      }
      client.frame(frames.at(-1));
      await settle();
      for (const [site, expected] of [
        ["r1.googlevideo.com", "NL"],
        ["twitch.tv", "NL"],
        ["chatgpt.com", "JP"],
        ["private.files.youtube.com", "JP"],
        ["files.youtube.com", "bypass"],
        ["notyoutube.com", "bypass"],
      ]) {
        const answer = client.send("status", {}, "https://" + site);
        assert.equal(answer.country || answer.status, expected);
        if (expected !== "bypass") assert.equal(answer.latencyMs, expected === "NL" ? 36 : 62);
        else assert.equal(answer.latencyMs, undefined);
      }
      if (large) {
        const endpoint = "https://catalog-1849.large.example";
        assert.equal(client.send("status", {}, endpoint).country, "NL");
        client.frame({ state: "pending", keep: frames[0].batch });
        await settle();
        assert.equal(client.send("status", {}, endpoint).country, "NL");
        const installs = client.registered;
        for (const part of frames) {
          client.frame(part);
          await settle();
          assert.equal(client.send("status", {}, endpoint).country, "NL");
        }
        assert.equal(client.registered, installs, "New timing does not replace the region during assembly");
        client.frame(frames[0]);
        client.frame({ state: "pending", keep: frames[0].batch });
        await settle();
        assert.equal(client.position({ url: endpoint }), null, "Interrupted refresh fails closed");
        for (const part of frames) client.frame(part);
        await settle();
        assert.equal(client.send("status", {}, endpoint).country, "NL");
        client.frame({ state: "pending", keep: "unknown" });
        await settle();
        assert.equal(client.position({ url: endpoint }), null);
      }
    }
  },
);

test(
  "Desktop preserves V2Fly exact hosts and suffixes across the native bridge",
  { skip: !process.env.REGION_TEST_DLL },
  async () => {
    const client = worker();
    await settle();
    for (const frame of desktopFrames(false, true)) client.frame(frame);
    await settle();
    const status = (host) => client.send("status", {}, "https://" + host + "/");
    for (const site of ["only.edge.test", "channel.youtube", "new.delivery.test"])
      assert.equal(status(site).country, "NL");
    for (const site of ["child.only.edge.test", "notonly.edge.test", "old.delivery.test", "notyoutube.com"])
      assert.equal(status(site).status, "bypass");
    assert.match(status("only.edge.test").reason, /Точный хост/);
  },
);

test("An exact exemption affects only the host, including content scripts and headers", async () => {
  const client = worker();
  await settle();
  const frame = sharedBrowserFrame();
  frame.browser.version = 3;
  frame.browser.domains = [
    ["video.org", 1, "Video", "domain"],
    ["one.video.org", 0, "", "full"],
    ["paid.video.org", 2, "Work", "full"],
  ];
  client.frame(frame);
  await settle();
  const status = (host) => client.send("status", {}, "https://" + host + "/");
  assert.equal(status("one.video.org").status, "bypass");
  assert.equal(status("a.one.video.org").country, "NL");
  assert.equal(status("paid.video.org").country, "JP");
  assert.equal(status("a.paid.video.org").country, "NL");
  assert.ok(
    client.rules.some(
      (rule) =>
        rule.action.type === "allow" &&
        rule.priority === 2 &&
        rule.condition.resourceTypes.includes("main_frame"),
    ),
  );
  assert.ok(client.scripts.some((script) => script.matches.includes("*://paid.video.org/*")));
  assert.ok(client.scripts.some((script) => script.excludeMatches.includes("*://one.video.org/*")));
});

test("Exact hosts share header rules without including subdomains at the Chrome regex limit", async () => {
  const client = worker();
  await settle();
  for (const size of [1000, 1001]) {
    const frame = sharedBrowserFrame();
    frame.browser.version = 3;
    frame.browser.domains = Array.from({ length: size }, (_, index) => [
      "host" + index + ".video.test",
      1,
      "Video",
      "full",
    ]);
    client.frame(frame);
    await settle();
    assert.equal(client.rules.length, 1);
    const condition = client.rules[0].condition;
    assert.equal(condition.requestDomains.length, size);
    assert.equal(client.scripts.length, 2);
    assert.equal(client.scripts[0].matches.length, size);
    const depth = new RegExp(condition.regexFilter);
    for (const name of ["host0.video.test", "host" + (size - 1) + ".video.test"]) {
      assert.ok(depth.test("https://" + name + ":8090/"));
      assert.ok(!depth.test("https://child." + name + "/"));
      assert.equal(client.send("status", {}, "https://" + name).country, "NL");
      assert.equal(client.send("status", {}, "https://child." + name).status, "bypass");
    }
  }
});

test(
  "The three largest exact-host categories apply together and clear on replacement",
  { skip: !process.env.REGION_TEST_DLL },
  async () => {
    const client = worker();
    await settle();
    for (const frame of categoryFrames()) client.frame(frame);
    await settle();
    const exact = client.rules.filter((rule) => rule.condition.regexFilter);
    assert.ok(exact.length > 0 && exact.length < 1000);
    assert.equal(
      exact.reduce((sum, rule) => sum + rule.condition.requestDomains.length, 0),
      1044,
    );
    const host = exact[0].condition.requestDomains[0];
    assert.equal(client.send("status", {}, "https://" + host).country, "NL");
    assert.equal(client.send("status", {}, "https://child." + host).status, "bypass");
    client.frame(sharedBrowserFrame());
    await settle();
    assert.equal(client.send("status", {}, "https://" + host).status, "bypass");
    assert.ok(!client.rules.some((rule) => rule.condition.regexFilter));
  },
);

test("An unsupported table clears the previous region before any new registration", async () => {
  const client = worker();
  await settle();
  client.frame(sharedBrowserFrame());
  await settle();
  const registrations = client.registered;
  const frame = sharedBrowserFrame();
  frame.browser.version = 3;
  frame.browser.domains = [
    ["host.test", 1, "Video", "full"],
    ["edge.host.test", 2, "Work", "full"],
  ];
  client.chrome.declarativeNetRequest.MAX_NUMBER_OF_REGEX_RULES = 1;
  client.frame(frame);
  await settle();
  assert.equal(client.send("status", {}, "https://host.test").status, "ruleLimit");
  assert.equal(client.registered, registrations);
  assert.equal(client.rules.length + client.scripts.length, 0);
  assert.equal(client.position({ url: "https://host.test" }), null);
  client.frame(sharedBrowserFrame());
  await settle();
  assert.equal(client.send("status", {}, "https://video.org").country, "NL");
});

test("Only an explicit popup request forwards one verified hostname to a compatible Desktop", async () => {
  const client = worker();
  await settle();
  const channel = client.connections[0];
  const outbound = [];
  channel.postMessage = (data) => outbound.push(structuredClone(data));
  const replies = [];
  function inspect(site, sender = {}) {
    client.chrome.runtime.onMessage.emit(
      { type: "inspect", site },
      { id, url: base + "popup.html", ...sender },
      (reply) => replies.push(reply.result),
    );
  }
  inspect("site.test");
  await settle();
  assert.deepEqual(replies, ["unavailable"]);
  client.frame({ state: "desktop_off", canInspect: true });
  client.frame(sharedBrowserFrame());
  client.chrome.tabs.query = async () => [{ id: 2, url: "https://site.test/path?private=yes#anchor" }];
  assert.equal(client.status().canInspect, true);
  inspect("site.test", { url: "https://site.test/", tab });
  inspect("site.test", { id: "another" });
  inspect("elsewhere.test");
  inspect("site.test/path");
  await settle();
  assert.deepEqual(outbound, []);
  assert.deepEqual(replies, ["unavailable", "changed", "changed"]);
  inspect("site.test");
  await settle();
  assert.deepEqual(outbound, [{ inspect: "site.test" }]);
  inspect("site.test");
  await settle();
  assert.equal(replies.at(-1), "busy");
  const count = client.registered;
  client.frame({ inspectResult: "opened" });
  await settle();
  assert.equal(replies.at(-1), "opened");
  assert.equal(client.registered, count);
  assert.equal(client.send("status", {}, "https://video.org").status, "ready");
  client.chrome.tabs.query = async () => [{ ...tab, incognito: true }];
  inspect("site.test");
  await settle();
  assert.equal(replies.at(-1), "changed");
  assert.equal(outbound.length, 1);
  inspect("");
  await settle();
  assert.deepEqual(outbound.at(-1), { inspect: "" });
  channel.disconnect();
  await settle();
  assert.equal(replies.at(-1), "unavailable");
});

test("Tab domains use the active document, distinguish projections and forward only selected hosts", async () => {
  const client = worker();
  await settle();
  const outbound = [];
  client.connections[0].postMessage = (data) => outbound.push(structuredClone(data));
  client.frame({ state: "desktop_off", canInspect: true, canDomains: true });
  client.frame(sharedBrowserFrame());
  await settle();
  const page = { id: 2, url: "https://video.org/checkout?secret=value" };
  client.chrome.tabs.query = async () => [page];
  let documentId = "current";
  const resources = ["https://cdn.video.org/one", "https://cdn.video.org/two", "https://127.0.0.1/",
    "https://localhost/", "https://user:password@files.video.org/pay?token=value", "data:text/plain,private"];
  client.chrome.scripting.executeScript = async ({ target, world, func, args }) => {
    assert.equal(target.tabId, 2);
    assert.equal(target.allFrames, true);
    assert.equal(world, "ISOLATED");
    const result = vm.runInNewContext("(" + func.toString() + ")(limit)", {
      URL, location: new URL(page.url), limit: args[0],
      performance: { getEntriesByType: () => resources.map((name) => ({ name })) },
    });
    return [{ frameId: 0, documentId, result },
      { frameId: 3, result: { site: "work.org", hosts: ["closed.work.org"] } }];
  };
  const sender = { id, url: base + "popup.html" };
  const query = (action, extra = {}) => new Promise((resolve) => client.chrome.runtime.onMessage.emit(
    { type: "tabDomains", action, site: "video.org", tabId: 2, solo: false, ...extra },
    sender, (reply) => resolve(structuredClone(reply)),
  ));
  client.chrome.runtime.onMessage.emit({ type: "tabDomains", action: "lookup" },
    { id, tab, url: page.url }, () => assert.fail("Page cannot request domains"));
  const summary = await query("summary");
  assert.deepEqual(summary.rows.map((row) => [row.host, row.same]), [
    ["video.org", true], ["work.org", false], ["cdn.video.org", true],
    ["files.video.org", false], ["closed.work.org", false],
  ]);
  assert.deepEqual(outbound, []);
  const lookup = query("lookup");
  await settle();
  assert.deepEqual(outbound, [{ domains: "lookup", site: "video.org", hosts: summary.rows.map((row) => row.host) }]);
  const service = { id: "payments", name: "Payments", count: 8, apps: 0 };
  client.frame({ domainResult: { result: "ok", matches: [null, service, null, null, null] } });
  assert.deepEqual((await lookup).rows[1].service, service);
  const selection = { documentId, selected: ["work.org"], service: "payments" };
  const preview = query("preview", selection);
  await settle();
  assert.deepEqual(outbound[1], { domains: "preview", site: "video.org", hosts: ["work.org"], service: "payments" });
  client.frame({ domainResult: { result: "opened" } });
  assert.equal((await preview).result, "opened");
  assert.equal(client.send("status", {}, "https://video.org").status, "ready");
  const grouped = sharedBrowserFrame();
  grouped.browser.routes[1].exitIndex = 0;
  grouped.browser.routes.push({ ...grouped.browser.routes[1], name: "Одна страна", exitIndex: 1 });
  grouped.browser.routes.push({ ...grouped.browser.routes[1], name: "Общий выход" });
  grouped.browser.domains.push(["media.test", 4, ""], ["chat.test", 5, ""]);
  resources.push("https://media.test/", "https://chat.test/");
  client.frame(grouped);
  await settle();
  const sameCountry = await query("summary");
  assert.equal(sameCountry.rows.find((row) => row.host === "media.test").same, false);
  assert.equal(sameCountry.rows.find((row) => row.host === "chat.test").same, true);
  assert.equal((await query("preview", { ...selection, selected: ["invented.test"] })).result, "changed");
  documentId = "reloaded";
  assert.equal((await query("preview", selection)).result, "changed");
  resources.push(...Array.from({ length: 100 }, (_, i) => "https://asset" + i + ".test/path"));
  const bounded = await query("summary");
  assert.equal(bounded.limited, true);
  assert.equal(bounded.rows.length, 64);
  page.incognito = true;
  assert.equal((await query("lookup")).result, "changed");
  assert.equal(outbound.length, 2);
});

test("Latency changes leave matching regions in place and reject invalid readings", async () => {
  const client = worker();
  const frame = sharedBrowserFrame();
  client.frame(frame);
  await settle();
  const count = client.registered;
  const host = "https://video.org/";
  frame.browser.routes[1].latencyMs = 34;
  client.frame(frame);
  await settle();
  assert.equal(client.send("status", {}, host).latencyMs, 34);
  assert.equal(client.registered, count);
  frame.browser.routes[1].latencyMs = 0;
  client.frame(frame);
  await settle();
  assert.equal(client.status().status, "unavailable");
  client.frame(sharedBrowserFrame());
  await settle();
  const bad = sharedBrowserFrame();
  bad.browser.routes[0].latencyMs = 45;
  client.frame(bad);
  await settle();
  assert.equal(client.status().status, "unavailable");
});

test("Popup does not keep a comparison if the active tab changes during inspection", async () => {
  const { elements, chrome } = await openPopup();
  chrome.scripting.executeScript = async () => {
    chrome.tabs.query = async () => [{ ...tab, id: 6 }];
    return [{ result: ["nl-NL", "Europe/Amsterdam"] }];
  };
  await elements.check.click();
  assert.equal(elements.localeActual.hidden, true);
  assert.equal(elements.zoneActual.hidden, true);
  assert.match(elements.result.textContent, /Нет доступа/);
});
