// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

/** @file Проверки команд Chrome, сообщений моста и смены региона. */
"use strict";
const vm = require("node:vm");
const fs = require("node:fs");
const path = require("node:path");
const crypto = require("node:crypto");
const { execFileSync } = require("node:child_process");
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
  .replace(/./g, (x) => String.fromCharCode(97 + parseInt(x, 16)));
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
     * @param {Function} f Функция подписчика.
     */
    addListener(f) {
      handlers.push(f);
    },

    /**
     * Передать событие всем подписчикам.
     * @param {...unknown} args Аргументы события.
     */
    emit(...args) {
      for (const f of handlers) f(...args);
    },
  };
}

/**
 * Дождаться завершения очереди фоновых событий.
 * @returns {Promise<void>} Завершение нескольких циклов обработки.
 */
async function settle() {
  for (let i = 0; i < 3; i++) await new Promise((resolve) => setImmediate(resolve));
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
  let timer = 0;
  const chrome = {
    runtime: {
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
    },
    alarms: {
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
    },
    action: {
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
    },
    declarativeNetRequest: {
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
    },
    scripting: {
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
        state.scripts = state.scripts.filter((x) => !ids.includes(x.id));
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
    },
    tabs: {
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
    },
  };
  vm.runInNewContext(
    read("extension/routes.js") + "\n" + read("extension/worker.js"),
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
       * @param {number} n Номер таймера.
       */
      clearTimeout(n) {
        state.timers.delete(n);
      },
    },
    { timeout: 3000 },
  );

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
  assert.ok(read("src/Chrome/RegionWire.cs").includes(base));
  assert.ok(read("src/Chrome/RegionWire.cs").includes(host.name));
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
  const w = worker(true);
  await settle();
  assert.equal(w.scripts.length + w.rules.length, 0);
  assert.deepEqual(
    w.calls.map((x) => x.world),
    ["MAIN", "ISOLATED"],
  );
  assert.ok(w.calls.every((x) => x.func && x.target.tabId === 2));
  w.chrome.runtime.onStartup.emit();
  w.chrome.runtime.onInstalled.emit();
  assert.equal(w.connections.length, 1);
  assert.equal(w.alarm.periodInMinutes, 1);
});

test("Ready, heartbeat, changed exit, offline and permission isolation", async () => {
  const w = worker();
  await settle();
  w.frame({ state: "pending" });
  await settle();
  assert.equal(w.position(), null);
  w.frame(ready);
  await settle();
  assert.deepEqual(w.status(), { status: "ready", country: "NL", locale: "nl-NL", zone: "Europe/Amsterdam" });
  assert.deepEqual(w.position(), { latitude: 52.37, longitude: 4.895, accuracy: 20000 });
  assert.equal(w.position({ id: "untrusted" }), undefined);
  assert.equal(w.position({ url: "http://site.test/" }), null);
  assert.equal(w.position({ tab: { ...tab, incognito: true } }), undefined);
  assert.equal(w.send("status", { tab, url: tab.url }), undefined);
  assert.equal(w.badge, "ON");
  assert.equal(w.rules[0].action.requestHeaders[0].value, "nl-NL,nl;q=0.9");
  assert.ok(w.scripts.every((x) => !x.persistAcrossSessions && x.allFrames && x.runAt === "document_start"));
  assert.deepEqual(w.scripts[1].js, [
    "data/country/NL.js",
    "data/zone/Europe~Amsterdam.js",
    "page-region.js",
  ]);
  assert.deepEqual(
    w.calls.map((x) => x.world),
    ["ISOLATED", "MAIN"],
  );
  assert.ok(w.calls.every((x) => x.target.tabId === 2));
  for (let i = 0; i < 10; i++) w.frame({ ...ready });
  await settle();
  assert.equal(w.registered, 1);
  w.frame(jp);
  assert.equal(w.position(), null);
  await settle();
  assert.equal(w.status().locale, "ja-JP");
  assert.equal(w.position().latitude, jp.latitude);
  assert.equal(w.registered, 2);
  w.frame({ state: "offline" });
  assert.equal(w.position(), null);
  await settle();
  assert.equal(w.badge, "");
  assert.equal(w.rules.length + w.scripts.length, 0);
  assert.ok(w.calls.slice(-2).every((c) => typeof c.func === "function"));
});

test("Reset on loss of trust or on a malformed packet", async () => {
  const w = worker();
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
    w.frame(ready);
    await settle();
    assert.equal(w.badge, "ON");
    w.frame(packet);
    await settle();
    assert.equal(w.position(), null);
    assert.equal(w.scripts.length + w.rules.length, 0);
    assert.notEqual(w.status().status, "ready");
  }
});

test("Disconnect, alarm, manual retry, heartbeat expiry and stale native port", async () => {
  const w = worker();
  await settle();
  const old = w.connections[0];
  w.frame(ready);
  await settle();
  old.disconnect();
  await settle();
  assert.equal(w.status().status, "unlinked");
  assert.equal(w.rules.length + w.scripts.length, 0);
  w.send("retry", { url: tab.url, tab });
  assert.equal(w.connections.length, 1);
  w.send("retry");
  assert.equal(w.connections.length, 2);
  old.onMessage.emit(ready);
  await settle();
  assert.equal(w.position(), null);
  w.frame(jp);
  await settle();
  assert.equal(w.status().country, "JP");
  assert.equal(w.timers.size, 1);
  const timeout = [...w.timers.values()][0];
  assert.ok(timeout.ms <= 20000);
  timeout.fn();
  await settle();
  assert.equal(w.connections.length, 3);
  assert.equal(w.rules.length + w.scripts.length, 0);
  w.connections.at(-1).disconnect();
  w.chrome.alarms.onAlarm.emit(w.alarm);
  assert.equal(w.connections.length, 4);
});

test("No partial application after rejection of the HTTP header rule", async () => {
  const w = worker();
  await settle();
  w.rejectHeader = true;
  w.frame(ready);
  await settle();
  assert.equal(w.status().status, "error");
  assert.equal(w.rules.length + w.scripts.length, 0);
  assert.equal(w.position(), null);
  w.rejectHeader = false;
  w.frame(ready);
  await settle();
  assert.equal(w.status().status, "ready");
});

test("A disconnect wins over a delayed Chrome registration and rapid state changes", async () => {
  const w = worker();
  await settle();
  let resolve;
  w.block = new Promise((r) => (resolve = r));
  w.frame(ready);
  await settle();
  w.frame(jp);
  w.frame({ state: "offline" });
  resolve();
  await settle();
  assert.equal(w.status().status, "offline");
  assert.equal(w.position(), null);
  assert.equal(w.rules.length + w.scripts.length, 0);
  assert.ok(!w.calls.some((x) => x.files));
});

test(
  "Real serialized desktop sample reaches the background worker",
  { skip: !process.env.REGION_TEST_DLL },
  async () => {
    const bytes = execFileSync("dotnet", [process.env.REGION_TEST_DLL, "--region-frame"]);
    assert.equal(bytes.readUInt32LE(0), bytes.length - 4);
    const frame = JSON.parse(bytes.subarray(4).toString("utf8"));
    assert.deepEqual(frame, ready);
    const w = worker();
    await settle();
    w.frame(frame);
    await settle();
    assert.equal(w.status().locale, "nl-NL");
    assert.equal(w.position().accuracy, 20000);
  },
);

test("Popup checks actual tab language and timezone only on demand and handles restricted tabs", async () => {
  const html = read("extension/popup.html");
  const elements = Object.fromEntries(
    [...html.matchAll(/id="(\w+)"/g)].map(([, name]) => [
      name,
      {
        dataset: {},
        style: {},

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
  const document = { body: {}, getElementById: (name) => elements[name] };
  let tick,
    count = 0,
    response = { status: "ready", locale: "nl-NL", zone: "Europe/Amsterdam", country: "NL" };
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
        assert.deepEqual([...args], ["nl-NL", "Europe/Amsterdam"]);
        return [{ result: ++count === 1 ? [true, true] : [true, false] }];
      },
    },
  };
  vm.runInNewContext(read("extension/popup.js"), {
    chrome,
    document,
    URL,
    setInterval(f) {
      tick = f;
    },
  });
  await settle();
  assert.equal(elements.country.textContent, "Нидерланды");
  assert.equal(elements.flag.style.backgroundPosition, "44% 52%");
  assert.equal(elements.actions.hidden, false);
  assert.equal(count, 0);
  await elements.check.click();
  assert.equal(elements.result.dataset.ok, "true");
  await elements.check.click();
  assert.equal(elements.result.dataset.ok, "false");
  assert.match(elements.result.textContent, /пояс отличается/);
  chrome.tabs.query = async () => [{ id: 123, url: "chrome://settings/" }];
  await elements.check.click();
  assert.equal(count, 2);
  assert.match(elements.result.textContent, /Нет доступа/);
  response = { status: "ready", locale: "ja-JP", zone: "Asia/Tokyo", country: "JP" };
  await tick();
  assert.equal(elements.country.textContent, "Япония");
  assert.equal(elements.flag.style.backgroundPosition, "60% 36%");
  response = { status: "offline" };
  await tick();
  assert.equal(elements.region.hidden, true);
  assert.equal(elements.country.textContent, "");
  assert.equal(elements.flag.style.backgroundPosition, "");
  assert.equal(elements.actions.hidden, true);
  assert.equal(elements.result.hidden, true);
});

test("Mixed Chrome routing scopes headers, page scripts, coordinates and popup to the same domains", async () => {
  const w = worker();
  await settle();
  const scoped = {
    ...ready,
    state: "scoped",
    defaultProxy: true,
    domains: ["+inside.direct.test", "-direct.test", "-out.inside.direct.test"],
  };
  w.frame(scoped);
  await settle();
  assert.equal(w.badge, "ON");
  assert.equal(w.rules.length, 2);
  assert.equal(w.scripts.length, 4);
  assert.deepEqual(w.scripts[0].excludeMatches, ["*://*.direct.test/*"]);
  assert.deepEqual(w.rules[1].condition.requestDomains, ["inside.direct.test"]);
  assert.deepEqual(w.rules[1].condition.excludedRequestDomains, ["out.inside.direct.test"]);
  assert.ok(w.calls.every((c) => !c.files));
  for (const [site, enabled] of [
    ["direct.test", false],
    ["x.direct.test", false],
    ["notdirect.test", true],
    ["inside.direct.test", true],
    ["a.inside.direct.test", true],
    ["out.inside.direct.test", false],
  ]) {
    const url = "https://" + site + "/";
    assert.equal(Boolean(w.position({ url })), enabled);
    assert.equal(w.send("status", {}, url).status, enabled ? "ready" : "bypass");
  }
  w.frame({ ...scoped, defaultProxy: false, domains: ["+work.test", "-cdn.work.test"] });
  await settle();
  assert.equal(w.rules.length, 1);
  assert.equal(w.scripts.length, 2);
  assert.deepEqual(w.scripts[1].matches, ["*://*.work.test/*"]);
  assert.equal(w.position(), null);
  w.frame({ state: "direct" });
  await settle();
  assert.equal(w.status().status, "direct");
  assert.equal(w.scripts.length + w.rules.length, 0);
  for (const name of [
    "*.test",
    "-*.test",
    "+bad/path.test",
    "-127.0.0.1",
    "+a..test",
    "+a b.test",
    "+x://test.org",
  ]) {
    w.frame({ ...scoped, domains: [name] });
    await settle();
    assert.equal(w.status().status, "error");
    assert.equal(w.scripts.length + w.rules.length, 0);
  }
  w.frame(ready);
  await settle();
  assert.ok(w.position());
});

test("A malformed desktop scope cannot become a global region", async () => {
  const w = worker();
  await settle();
  for (const domains of [
    [],
    null,
    "example.org",
    [42],
    ["+example.org", "-example.org"],
    Array.from({ length: 129 }, (_, i) => "+" + i + ".example.org"),
  ]) {
    w.frame(ready);
    await settle();
    w.frame({ ...ready, state: "scoped", defaultProxy: true, domains });
    await settle();
    assert.equal(w.status().status, "error");
    assert.equal(w.position(), null);
    assert.equal(w.scripts.length + w.rules.length, 0);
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
    const w = worker();
    await settle();
    w.frame(frame);
    await settle();
    for (const [name, route] of [
      ["other.test", "ready"],
      ["files.example.test", "bypass"],
      ["cdn.secure.files.example.test", "ready"],
      ["local.test", "bypass"],
    ])
      assert.equal(w.send("status", {}, "https://" + name + "/").status, route);
    w.connections[0].disconnect();
    await settle();
    assert.equal(w.rules.length + w.scripts.length, 0);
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
      const data = execFileSync("dotnet", [
        process.env.REGION_TEST_DLL,
        large ? "--large-browser-frames" : "--browser-frames",
      ]);
      const frames = [];
      for (let offset = 0; offset < data.length; ) {
        const length = data.readUInt32LE(offset);
        offset += 4;
        assert.ok(length > 0 && length <= 49152);
        frames.push(JSON.parse(data.subarray(offset, offset + length).toString("utf8")));
        offset += length;
      }
      assert.equal(frames.length > 1, large);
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
      }
      if (large) {
        const endpoint = "https://catalog-1849.large.example";
        assert.equal(client.send("status", {}, endpoint).country, "NL");
        client.frame({ state: "pending", keep: frames[0].batch });
        await settle();
        assert.equal(client.send("status", {}, endpoint).country, "NL");
        client.frame({ state: "pending", keep: "unknown" });
        await settle();
        assert.equal(client.position({ url: endpoint }), null);
      }
    }
  },
);
