// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

/** @file Проверки настроек, авторизации и переключения самостоятельного режима. */
"use strict";
const vm = require("node:vm"),
  fs = require("node:fs"),
  path = require("node:path"),
  test = require("node:test");
const assert = require("node:assert/strict");

/**
 * Прочитать файл расширения.
 * @param {string} name Имя ресурса.
 * @returns {string} Содержимое файла.
 */
const read = (name) => fs.readFileSync(path.join(__dirname, "../extension", name), "utf8");
const manifest = JSON.parse(read("manifest.json"));
const profile = {
  name: "Рабочий",
  host: "proxy.test",
  scheme: "https",
  port: 8443,
  username: "demo",
  password: "sample_S3cret",
};
const valid = { country: "JP", zone: "Asia/Tokyo", latitude: 35, longitude: 140, accuracy: 10000 };
const origin = "chrome-extension://test/";

/**
 * Подготовить событие с уникальными обработчиками.
 * @returns {Object} Имитация события Chrome.
 */
function event() {
  const listeners = new Set();
  return {
    /**
     * Зарегистрировать тестовый обработчик.
     * @param {Function} listener Функция подписчика.
     */
    addListener(listener) {
      listeners.add(listener);
    },

    /**
     * Вызвать подписчиков события.
     * @param {...unknown} args Аргументы события.
     * @returns {Array} Результаты обработчиков.
     */
    emit(...args) {
      return [...listeners].map((listener) => listener(...args));
    },
  };
}

/**
 * Создать тестовое хранилище в памяти.
 * @returns {Object} Операции чтения, записи и удаления.
 */
function storage() {
  const state = {};
  return {
    state,

    /**
     * Прочитать тестовые настройки.
     * @param {unknown} keys Ключ или список ключей.
     * @returns {Promise<Object>} Выбранные настройки.
     */
    async get(keys) {
      return Object.fromEntries([keys].flat().map((key) => [key, state[key]]));
    },

    /**
     * Запомнить копию настроек.
     * @param {Object} changes Изменяемые поля.
     * @returns {Promise<void>} Завершение записи.
     */
    async set(changes) {
      Object.assign(state, structuredClone(changes));
    },

    /**
     * Удалить тестовые записи.
     * @param {unknown} keys Ключ или список ключей.
     * @returns {Promise<void>} Завершение удаления.
     */
    async remove(keys) {
      for (const key of [keys].flat()) delete state[key];
    },
  };
}

/**
 * Смоделировать право расширения на изменение настройки.
 * @returns {Object} Тестовая настройка браузера.
 */
function setting() {
  let value = null;
  return {
    /**
     * Проверить управление настройкой.
     * @returns {Promise<Object>} Значение и источник управления.
     */
    async get() {
      return {
        value,
        levelOfControl: value ? "controlled_by_this_extension" : "controllable_by_this_extension",
      };
    },

    /**
     * Установить настройку обычного профиля Chrome.
     * @param {Object} setting Область и значение.
     * @returns {Promise<void>} Завершение записи.
     */
    async set(setting) {
      assert.equal(setting.scope, "regular_only");
      value = setting.value;
    },

    /**
     * Сбросить тестовую настройку.
     * @returns {Promise<void>} Завершение сброса.
     */
    async clear() {
      value = null;
    },
    current: () => value,
  };
}

/**
 * Воспроизвести асинхронное завершение чтения и записи профиля в IndexedDB.
 * @param {Map} data Хранилище тестового профиля.
 * @returns {Object} Транзакция с отдельным уведомлением о завершении.
 */
function transactionFor(data) {
  const transaction = {
    /**
     * Открыть хранилище тестового профиля.
     * @returns {Object} Методы доступа к записям.
     */
    objectStore() {
      return {
        /**
         * Запомнить копию зашифрованного пакета.
         * @param {Object} item Пакет с данными.
         * @param {string} key Ключ профиля.
         * @returns {Object} Тестовый запрос записи.
         */
        put(item, key) {
          data.set(key, structuredClone(item));
          queueMicrotask(() => transaction.oncomplete());
          return {};
        },

        /**
         * Прочитать пакет из тестовой базы.
         * @param {string} key Ключ профиля.
         * @returns {Object} Запрос с результатом.
         */
        get(key) {
          queueMicrotask(() => transaction.oncomplete());
          return { result: data.get(key) };
        },
      };
    },
  };
  return transaction;
}

/**
 * Открывать тестовую базу без доступа к профилю браузера.
 * @param {Map} data Хранилище тестовых значений.
 * @returns {Object} API подключения к IndexedDB.
 */
function testDatabase(data) {
  return {
    /**
     * После создания обработчика сообщить об успешном подключении.
     * @returns {Object} Запрос на открытие базы.
     */
    open() {
      const request = {
        result: {
          /** Завершить тестовое соединение с базой. */
          close() {},
          transaction: () => transactionFor(data),
        },
      };
      queueMicrotask(() => request.onsuccess());
      return request;
    },
  };
}

/**
 * Реализовать управление регистрацией скриптов в изолированном наборе.
 * @param {Map} scripts Действующие регистрации по идентификатору.
 * @returns {Object} Тестовая реализация chrome.scripting.
 */
function standaloneScripting(scripts) {
  return {
    /**
     * Выбрать зарегистрированные скрипты.
     * @param {Object} filter Запрошенные идентификаторы.
     * @returns {Promise<Object[]>} Активные регистрации.
     */
    async getRegisteredContentScripts({ ids }) {
      return ids ? ids.map((id) => scripts.get(id)).filter(Boolean) : [...scripts.values()];
    },

    /**
     * Снять тестовые регистрации.
     * @param {Object} filter Идентификаторы скриптов.
     * @returns {Promise<void>} Завершение операции.
     */
    async unregisterContentScripts({ ids }) {
      ids.forEach((id) => scripts.delete(id));
    },

    /**
     * Добавить скрипты в тестовый браузер.
     * @param {Object[]} items Регистрации.
     * @returns {Promise<void>} Завершение регистрации.
     */
    async registerContentScripts(items) {
      items.forEach((script) => scripts.set(script.id, script));
    },

    /**
     * Заменить настройки тестовых скриптов.
     * @param {Object[]} items Новые регистрации.
     * @returns {Promise<void>} Завершение обновления.
     */
    async updateContentScripts(items) {
      items.forEach((script) => scripts.set(script.id, script));
    },
  };
}

/**
 * Создать переключаемые разрешения и сохранять настройки, переданные в Chrome.
 * @param {Object} state Состояние данного тестового окружения.
 * @returns {Object} Подмена доступных расширению API.
 */
function standaloneChrome(state) {
  const { channel, proxy, rtc, local, session, scripts } = state;
  return {
    action: { async setBadgeText() {}, async setBadgeBackgroundColor() {} },
    runtime: {
      id: "test",
      getManifest: () => structuredClone(manifest),
      getURL: (file) => origin + file,
      onMessage: event(),
      onStartup: event(),
      onInstalled: event(),
      connectNative: () => channel,
    },
    permissions: {
      onAdded: event(),
      onRemoved: event(),

      /**
       * Проверить запрос дополнительных разрешений.
       * @param {Object} opts Набор разрешений.
       * @returns {Promise<boolean>} Решение тестового пользователя.
       */
      async contains(opts) {
        assert.deepEqual([...opts.permissions], manifest.optional_permissions);
        return state.granted;
      },
    },
    proxy: { settings: proxy },
    privacy: { network: { webRTCIPHandlingPolicy: rtc } },
    storage: { local, session },
    webRequest: { onAuthRequired: event() },
    alarms: { async get() {}, async clear() {}, async create() {}, onAlarm: event() },
    tabs: {
      /**
       * Получить вкладки тестового окна.
       * @returns {Promise<Object[]>} Открытые вкладки.
       */
      async query() {
        return [];
      },
    },
    declarativeNetRequest: {
      /**
       * Обновить правила заголовков в памяти.
       * @param {Object} changes Изменения правил.
       * @returns {Promise<void>} Завершение обновления.
       */
      async updateSessionRules(changes) {
        state.rules = changes.addRules;
      },
    },
    scripting: standaloneScripting(scripts),
  };
}

/**
 * Исполнить обработчик расширения с тестовым источником региона и локальными хранилищами.
 * @param {Object} chrome Изолированные API браузера.
 * @param {Object} state Счётчики и сохранённые пакеты.
 */
function runStandalone(chrome, state) {
  const ctx = vm.createContext({
    chrome,
    URL,
    AbortController,
    TextEncoder,
    TextDecoder,
    crypto: require("node:crypto").webcrypto,

    /**
     * Вернуть тестовые данные региона без сети.
     * @returns {Promise<Object>} Имитация ответа сервиса.
     */
    async fetch() {
      state.fetches++;
      if (state.lookup) return state.lookup();
      return {
        ok: true,

        /**
         * Прочитать тестовые координаты.
         * @returns {Promise<Object>} Данные региона.
         */
        async json() {
          return { country_code: "JP", timezone: "Asia/Tokyo", latitude: "35", longitude: 140, accuracy: 10 };
        },
      };
    },
    indexedDB: testDatabase(state.data),

    /**
     * Загрузить локальные скрипты в контекст теста.
     * @param {...string} names Имена файлов.
     */
    importScripts(...names) {
      for (const name of names) vm.runInContext(read(name), ctx);
    },

    /**
     * Подменить создание таймера.
     * @returns {number} Условный номер таймера.
     */
    setTimeout() {
      return 1;
    },

    /** Принять команду отмены тестового таймера. */
    clearTimeout() {},
  });
  vm.runInContext(read("worker.js"), ctx);
}

/**
 * Создать изолированный браузер с хранилищем и сетевыми заглушками.
 * @returns {Object} Команды и наблюдаемое состояние браузера.
 */
function env() {
  const state = {
    channel: { onDisconnect: event(), onMessage: event() },
    data: new Map(),
    scripts: new Map(),
    proxy: setting(),
    rtc: setting(),
    local: storage(),
    session: storage(),
    granted: false,
    fetches: 0,
    rules: [],
  };
  const chrome = standaloneChrome(state);
  runStandalone(chrome, state);

  /**
   * Передать команду от окна расширения.
   * @param {string} command Команда.
   * @param {Object} [args] Аргументы команды.
   * @returns {Promise<Object>} Ответ фонового обработчика.
   */
  const api = (command, args = {}) =>
    new Promise((resolve) => {
      chrome.runtime.onMessage.emit(
        { type: "solo", command, ...args },
        { id: "test", url: origin + "popup.html" },
        (value) => resolve(structuredClone(value)),
      );
    });

  /**
   * Воспроизвести запрос авторизации прокси.
   * @param {string} id Идентификатор запроса.
   * @param {Object} [extra] Изменения свойств события.
   * @returns {Promise<Object>} Решение обработчика авторизации.
   */
  const auth = (id, extra = {}) =>
    new Promise((resolve) => {
      chrome.webRequest.onAuthRequired.emit(
        { isProxy: true, requestId: id, challenger: { host: "proxy.test", port: 8443 }, ...extra },
        (value) => resolve(structuredClone(value)),
      );
    });

  return {
    api,
    auth,
    /**
     * Запустить периодическую проверку без ожидания ответа GeoJS.
     * @param {Function} lookup Ответ или имитация задержки сервиса.
     * @returns {Promise<void>} Подтверждение обработки события будильника.
     */
    async refresh(lookup) {
      state.lookup = lookup;
      chrome.alarms.onAlarm.emit({ name: "relative-solo-refresh" });
      await api("info");
      await new Promise((resume) => setImmediate(resume));
    },
    /**
     * Прочитать состояние для одного сайта без передачи пути.
     * @param {string} host Имя хоста.
     * @returns {Object} Ответ фоновой службы панели.
     */
    status(host) {
      let state;
      chrome.runtime.onMessage.emit(
        { type: "status", url: "https://" + host },
        { id: "test", url: origin + "popup.html" },
        (reply) => (state = reply),
      );
      return state;
    },
    chrome,
    proxy: state.proxy,
    rtc: state.rtc,
    channel: state.channel,
    data: state.data,
    local: state.local,
    session: state.session,
    scripts: state.scripts,

    /** Выдать тестовому расширению дополнительные разрешения. */
    grant() {
      state.granted = true;
      chrome.permissions.onAdded.emit({ permissions: manifest.optional_permissions });
    },

    /**
     * Создать демонстрационный профиль в самостоятельном режиме.
     * @returns {Promise<Object>} Состояние после сохранения.
     */
    async create() {
      this.grant();
      assert.equal((await api("mode", { mode: "solo" })).mode, "solo");
      const saved = await api("save", { index: -1, value: profile });
      assert.equal(saved.profiles.length, 1);
      return saved;
    },

    /** Число запросов региона. */
    get fetches() {
      return state.fetches;
    },

    /** Активные правила заголовков. */
    get rules() {
      return state.rules;
    },
  };
}

test("Desktop is default. Explicit permission gate and no background lookup or proxy", async () => {
  const client = env();
  assert.equal((await client.api("info")).mode, "desktop");
  assert.ok((await client.api("mode", { mode: "solo" })).error);
  assert.equal(client.proxy.current(), null);
  assert.equal(client.fetches, 0);
  let answered = false;
  client.chrome.runtime.onMessage.emit(
    { type: "solo", command: "save" },
    { id: "test", url: "https://site.test/" },
    () => (answered = true),
  );
  assert.equal(answered, false);
});
test("Encrypted local profiles and exact PAC suffix priority without inline credentials", async () => {
  const client = env(),
    saved = await client.create();
  assert.equal(saved.profiles[0].password, undefined);
  assert.equal(saved.profiles[0].username, undefined);
  assert.equal(client.data.get("proxy").key.extractable, false);
  assert.ok(!JSON.stringify([client.local.state, client.session.state]).includes(profile.password));
  assert.ok((await client.api("save", { index: -1, value: profile })).error);
  assert.ok(
    (
      await client.api("save", {
        index: 0,
        value: { ...profile, host: "different.test", username: "", password: "" },
      })
    ).error,
  );
  await client.api("domain", { name: "https://example.org/a", proxy: false });
  await client.api("domain", { name: "*.x.example.org", proxy: true });
  await client.api("domain", { name: "пример.рф", proxy: false });
  assert.ok((await client.api("domain", { name: "bad host" })).error);
  assert.equal((await client.api("start")).enabled, true);
  const pacScript = client.proxy.current().pacScript;
  assert.ok(pacScript.mandatory);
  assert.ok(!pacScript.data.includes(profile.username) && !pacScript.data.includes(profile.password));
  const resolve = vm.runInNewContext(pacScript.data + ";FindProxyForURL");
  assert.equal(resolve("", "a.EXAMPLE.org."), "DIRECT");
  assert.equal(resolve("", "x.example.org"), "HTTPS proxy.test:8443");
  assert.equal(resolve("", "notexample.org"), "HTTPS proxy.test:8443");
  assert.equal(resolve("", "xn--e1afmkfd.xn--p1ai"), "DIRECT");
  assert.ok((await client.api("remove", { index: 0 })).error);
  assert.equal(client.fetches, 0);
  assert.equal(client.rtc.current(), "disable_non_proxied_udp");
  await client.api("mode", { mode: "desktop" });
  assert.equal(client.proxy.current(), null);
  assert.equal(client.rtc.current(), null);
});
test("Only a matching authentication request for our current proxy gets a credential. Repeated 407 locks", async () => {
  const client = env();
  await client.create();
  await client.api("start");
  assert.deepEqual(await client.auth("a", { isProxy: false }), {});
  assert.deepEqual(await client.auth("a", { incognito: true }), {});
  assert.deepEqual(await client.auth("a", { challenger: { host: "other.org", port: 8443 } }), {});
  assert.deepEqual(await client.auth("a"), {
    authCredentials: { username: profile.username, password: profile.password },
  });
  assert.deepEqual(await client.auth("a"), { cancel: true });
  assert.deepEqual(await client.auth("b"), { cancel: true });
  await client.api("stop");
  assert.deepEqual(await client.auth("c"), {});
});
test("Opt-in region and direct site exceptions, WebRTC, release standalone proxy when Desktop starts", async () => {
  const client = env();
  await client.create();
  await client.api("settings", { rtc: "block", autoRegion: true });
  await client.api("domain", { name: "example.org", proxy: false });
  await client.api("start");
  await new Promise((resume) => setImmediate(resume));
  assert.ok(client.scripts.has("block-rtc"));
  assert.equal(client.fetches, 1);
  assert.equal(client.rules[0].condition.excludedRequestDomains[0], "example.org");
  client.channel.onMessage.emit({ state: "ready", ...valid });
  assert.equal((await client.api("info")).mode, "desktop");
  assert.equal(client.proxy.current(), null);
  assert.equal(client.rtc.current(), null);
  assert.ok(!client.scripts.has("block-rtc"));
  assert.ok((await client.api("mode", { mode: "solo" })).error);
});

test("Profile edits stay ordered and popup snapshots never expose login fields", async () => {
  const client = env();
  await client.create();
  const second = { ...profile, name: "Home", host: "second.test" };
  const [saved, selected] = await Promise.all([
    client.api("save", { index: -1, value: second }),
    client.api("choose", { index: 0 }),
  ]);
  assert.equal(saved.active, 1);
  assert.equal(selected.active, 0);
  assert.deepEqual(Object.keys(selected.profiles[1]).sort(), ["host", "name", "port", "scheme"]);
  assert.ok((await client.api("choose", { index: 2 })).error);
  assert.ok((await client.api("settings", { rtc: "invalid" })).error);
  const remaining = await client.api("remove", { index: 0 });
  assert.equal(remaining.active, 0);
  assert.deepEqual(
    remaining.profiles.map((item) => item.name),
    ["Home"],
  );
});

test("A proxy change during a challenge prevents credentials from being returned", async () => {
  const client = env();
  await client.create();
  await client.api("start");
  const save = client.session.set;
  client.session.set = async (value) => {
    await save(value);
    await client.proxy.clear();
  };
  assert.deepEqual(await client.auth("changed"), { cancel: true });
  assert.ok((await client.api("info")).error);
  assert.equal((await client.api("info")).enabled, false);
});

test("Standalone PAC and region agree on nested exceptions without reordering saved rules", async () => {
  const client = env();
  await client.create();
  await client.api("settings", { rtc: "off", autoRegion: true });
  await client.api("default", { proxy: false });
  const rules = [
    { name: "files.example.org", proxy: false },
    { name: "example.org", proxy: true },
    { name: "private.files.example.org", proxy: true },
  ];
  for (const rule of rules) await client.api("domain", rule);
  const started = await client.api("start");
  await new Promise((resolve) => setImmediate(resolve));
  assert.deepEqual(
    started.rules.items.map(({ name }) => name),
    rules.map(({ name }) => name),
  );
  const resolve = vm.runInNewContext(client.proxy.current().pacScript.data + ";FindProxyForURL");
  for (const [site, expected] of [
    ["example.org", true],
    ["cdn.files.example.org", false],
    ["a.private.files.example.org", true],
    ["notexample.org", false],
  ]) {
    let status;
    client.chrome.runtime.onMessage.emit(
      { type: "status", url: "https://" + site + "/" },
      { id: "test", url: origin + "popup.html" },
      (reply) => (status = reply.status),
    );
    assert.equal(status, expected ? "ready" : "bypass");
    assert.equal(resolve("", site), expected ? "HTTPS proxy.test:8443" : "DIRECT");
  }
  assert.equal(resolve("", "get.geojs.io"), "HTTPS proxy.test:8443");
  await client.api("stop");
  assert.equal((await client.api("start")).enabled, true);
});

test("GeoIP refresh preserves a scoped page and applies changes only to matching live documents", async () => {
  const client = env();
  await client.create();
  await client.api("settings", { rtc: "off", autoRegion: true });
  await client.api("default", { proxy: false });
  await client.api("domain", { name: "work.test", proxy: true });
  await client.api("domain", { name: "outside.work.test", proxy: false });
  const tab = { id: 8, url: "https://outside.work.test" };
  client.chrome.tabs.query = async () => [tab, { ...tab, id: 9, incognito: true }];
  const calls = [];
  client.chrome.scripting.executeScript = async ({ target, world, files, func }) => {
    calls.push({ target, world, files });
    if (func && world === "ISOLATED")
      return [
        { documentId: "main", result: tab.url },
        { documentId: "frame", result: "https://docs.work.test" },
        { documentId: "blank", result: "null" },
        { documentId: "missing" },
      ];
  };
  await client.api("start");
  await new Promise((resume) => setImmediate(resume));
  const injected = () =>
    calls
      .filter((call) => call.files)
      .map(({ target, world, files }) => [target.tabId, ...target.documentIds, world, files[0]]);
  assert.deepEqual(injected(), [
    [8, "frame", "ISOLATED", "position.js"],
    [8, "frame", "MAIN", "data/country/JP.js"],
  ]);
  calls.length = 0;
  const waiting = Promise.withResolvers();
  await client.refresh(() => waiting.promise);
  assert.equal(client.status("work.test").country, "JP");
  assert.equal(client.status("outside.work.test").status, "bypass");
  assert.equal(calls.length, 0);
  waiting.resolve({
    ok: true,
    json: async () => ({
      country_code: "JP",
      timezone: "Asia/Tokyo",
      latitude: 35,
      longitude: 140,
      accuracy: 10,
    }),
  });
  await new Promise((resume) => setImmediate(resume));
  assert.equal(calls.length, 0);
  await client.refresh(async () => ({
    ok: true,
    json: async () => ({ country_code: "JP", timezone: "Asia/Tokyo", latitude: 36, longitude: 139 }),
  }));
  assert.equal(calls.length, 0, "A new position does not reinstall the page scripts");
  let coordinates;
  client.chrome.runtime.onMessage.emit(
    { type: "position" },
    { id: "test", tab, url: "https://docs.work.test" },
    (reply) => (coordinates = reply),
  );
  assert.equal(coordinates.latitude, 36);
  await client.refresh(async () => ({
    ok: true,
    json: async () => ({ country_code: "NL", timezone: "Europe/Amsterdam", latitude: 52, longitude: 4 }),
  }));
  assert.equal(client.status("work.test").country, "NL");
  assert.deepEqual(injected(), [
    [8, "frame", "ISOLATED", "position.js"],
    [8, "frame", "MAIN", "data/country/NL.js"],
  ]);
  const late = Promise.withResolvers();
  await client.refresh(() => late.promise);
  await client.api("stop");
  late.resolve({
    ok: true,
    json: async () => ({ country_code: "JP", timezone: "Asia/Tokyo", latitude: 35, longitude: 140 }),
  });
  await new Promise((resume) => setImmediate(resume));
  assert.equal(client.status("work.test").status, "standby");
  assert.equal(client.scripts.size + client.rules.length, 0);
});

test("A failed lookup or changed PAC invalidates a previously confirmed region", async () => {
  const client = env();
  await client.create();
  await client.api("settings", { rtc: "off", autoRegion: true });
  await client.api("domain", { name: "direct.test", proxy: false });
  await client.api("start");
  await new Promise((resume) => setImmediate(resume));
  assert.equal(client.status("work.test").status, "ready");
  await client.refresh(async () => ({ ok: false }));
  assert.equal(client.status("work.test").status, "unavailable");
  assert.equal(client.scripts.size + client.rules.length, 0);
  await client.refresh();
  assert.equal(client.status("work.test").status, "ready");
  const late = Promise.withResolvers();
  await client.refresh(() => late.promise);
  await client.proxy.clear();
  late.resolve({
    ok: true,
    json: async () => ({ country_code: "JP", timezone: "Asia/Tokyo", latitude: 35, longitude: 140 }),
  });
  await new Promise((resume) => setImmediate(resume));
  assert.equal(client.status("work.test").status, "unavailable");
  assert.equal(client.scripts.size + client.rules.length, 0);
});

test("Only the exact GeoJS host overrides a direct PAC rule while automatic region is on", async () => {
  const client = env();
  await client.create();
  await client.api("domain", { name: "geojs.io", proxy: false });
  await client.api("domain", { name: "get.geojs.io", proxy: false });
  for (const autoRegion of [true, false]) {
    await client.api("settings", { rtc: "off", autoRegion });
    await client.api("start");
    await new Promise((resume) => setImmediate(resume));
    const resolve = vm.runInNewContext(client.proxy.current().pacScript.data + ";FindProxyForURL");
    for (const host of ["geojs.io", "GET.GEOJS.IO.", "child.get.geojs.io", "other.test"]) {
      const proxy = resolve("", host) !== "DIRECT";
      assert.equal(proxy, host === "other.test" || (autoRegion && host === "GET.GEOJS.IO."));
      if (autoRegion) assert.equal(client.status(host).status, proxy ? "ready" : "bypass");
    }
    if (autoRegion) {
      assert.deepEqual([...client.rules[1].condition.requestDomains], ["get.geojs.io"]);
      assert.deepEqual([...client.scripts.get("region-page-1").matches], ["*://get.geojs.io/*"]);
    }
    await client.api("stop");
  }
});

test("Replacing and removing a normalized domain preserves the standalone activation gate", async () => {
  const client = env();
  await client.create();
  await client.api("default", { proxy: false });
  await client.api("domain", { name: "*.Example.org", proxy: false });
  assert.ok((await client.api("start")).error);
  const result = await client.api("domain", { name: "https://example.org/a", proxy: true });
  assert.deepEqual(result.rules.items, [{ kind: "domain", name: "example.org", proxy: true }]);
  assert.equal((await client.api("start")).enabled, true);
  assert.ok((await client.api("domain", { name: "example.org", remove: true })).error);
  await client.api("stop");
  const empty = await client.api("domain", { name: "example.org", remove: true });
  assert.deepEqual(empty.rules.items, []);
  assert.ok((await client.api("start")).error);
});

test("The first Desktop projection releases standalone PAC even while the exit is being checked", async () => {
  const client = env();
  await client.create();
  await client.api("start");
  assert.ok(client.proxy.current());
  client.channel.onMessage.emit({
    state: "pending",
    browser: {
      version: 2,
      basis: "default",
      routes: [
        { name: "Остальные", kind: "direct" },
        { name: "Работа", kind: "proxy" },
      ],
      domains: [["work.test", 1, ""]],
    },
  });
  const result = await client.api("info");
  assert.equal(result.mode, "desktop");
  assert.equal(client.proxy.current(), null);
  assert.equal(client.rtc.current(), null);
  assert.ok((await client.api("mode", { mode: "solo" })).error);
});

/**
 * Вернуть элементы редактора без доступа к настоящему профилю браузера.
 * @returns {Object} Элементы, доступные панели и тесту.
 */
function panelControls() {
  const elements = new Map();
  /**
   * Создать элемент при первом обращении и сохранить его обработчики.
   * @param {string} id Идентификатор поля.
   * @returns {Object} Состояние виджета.
   */
  function byId(id) {
    if (!elements.has(id))
      elements.set(id, {
        parentElement: {},
        dataset: {},
        querySelectorAll: () => [],
        querySelector: () => byId("node"),
        /** Подписки клавиатуры не участвуют в этом сценарии. */
        addEventListener() {},
        /** Принять атрибуты доступности редактора. */
        setAttribute() {},
        /** Список профилей управляется выбранным индексом. */
        replaceChildren() {},
        /** Принять строку доменного правила. */
        append() {},
      });
    return elements.get(id);
  }
  const document = {
    createElement: () => byId("node"),
    querySelectorAll: () => [byId("profiles"), byId("defaultRoute")],
  };
  return { byId, document };
}

/**
 * Открыть настоящую панель на том же обработчике, что и остальные проверки PAC.
 * @param {Object} client Изолированная служба расширения.
 * @returns {Promise<Object>} Поля, команды и разблокировка первого ответа о вкладке.
 */
async function delayedPanel(client) {
  const { byId, document } = panelControls();
  const shown = Promise.withResolvers();
  const status = Promise.withResolvers();
  const commands = [];
  const runtime = {
    getManifest: () => manifest,
    /**
     * Доставить команду через обработчик фонового процесса.
     * @param {Object} message Сообщение панели.
     * @returns {Promise<Object>} Общедоступное состояние.
     */
    async sendMessage(message) {
      commands.push(message.command);
      return client.api(message.command, message);
    },
  };
  vm.runInNewContext(read("panel.js"), {
    byId,
    document,
    openPanel: (name) => {
      byId(name).open = true;
      byId(name).close = () => {
        byId(name).open = false;
      };
    },
    showError: (text = "") => {
      byId("error").hidden = !text;
      byId("error").textContent = text;
    },
    Option: class {},
    window: { scrollTo: () => {} },
    chrome: { runtime, storage: { onChanged: event() } },
    updateMode: () => {},
    check: () => {
      const first = commands.length === 1;
      shown.resolve();
      return first ? status.promise : Promise.resolve();
    },
  });
  await shown.promise;
  return { byId, commands, release: status.resolve };
}

test("A delayed status cannot discard a profile selection or send traffic to the old PAC", async () => {
  const client = env();
  await client.create();
  await client.api("save", { index: -1, value: { ...profile, name: "Office", host: "office.test" } });
  await client.api("choose", { index: 0 });
  const panel = await delayedPanel(client);
  const select = panel.byId("profiles");
  assert.equal(select.disabled, false);
  select.selectedIndex = 1;
  const choosing = select.onchange();
  assert.ok(panel.byId("toggle").disabled);
  await panel.byId("toggle").onclick();
  assert.equal(client.proxy.current(), null);
  await choosing;
  panel.release();
  await panel.byId("toggle").onclick();
  assert.deepEqual(panel.commands, ["info", "choose", "start"]);
  const resolve = vm.runInNewContext(client.proxy.current().pacScript.data + ";FindProxyForURL");
  assert.equal(resolve("", "outside.test"), "HTTPS office.test:8443");
});

test("Choosing direct by default during a status check keeps explicit proxy exceptions", async () => {
  const client = env();
  await client.create();
  await client.api("domain", { name: "work.test", proxy: true });
  const panel = await delayedPanel(client);
  const rule = panel.byId("defaultRoute");
  assert.equal(rule.disabled, false);
  panel.byId("routing").onclick();
  rule.value = "0";
  await panel.byId("saveRules").onclick();
  panel.release();
  await panel.byId("toggle").onclick();
  assert.deepEqual(panel.commands, ["info", "rules", "start"]);
  const resolve = vm.runInNewContext(client.proxy.current().pacScript.data + ";FindProxyForURL");
  assert.equal(resolve("", "outside.test"), "DIRECT");
  assert.equal(resolve("", "work.test"), "HTTPS proxy.test:8443");
});

test("Rejected and stale selections cannot silently start a different upstream", async () => {
  const client = env();
  await client.create();
  const panel = await delayedPanel(client);
  panel.release();
  const select = panel.byId("profiles");
  select.selectedIndex = 7;
  await select.onchange();
  assert.equal(select.selectedIndex, 0);
  assert.equal(panel.byId("error").hidden, false);
  // Сохранение из другого окна оставляет тот же индекс, но меняет сервер.
  await client.api("save", { index: 0, value: { ...profile, host: "new.test" } });
  await panel.byId("toggle").onclick();
  assert.equal(client.proxy.current(), null);
  assert.match(panel.byId("server").textContent, /new\.test/);
  assert.match(panel.byId("error").textContent, /изменились/);
  await client.api("domain", { name: "work.test", proxy: true });
  await client.api("default", { proxy: false });
  await panel.byId("toggle").onclick();
  assert.equal(client.proxy.current(), null);
  assert.equal(panel.byId("defaultRoute").value, "0");
  await panel.byId("toggle").onclick();
  const resolve = vm.runInNewContext(client.proxy.current().pacScript.data + ";FindProxyForURL");
  assert.equal(resolve("", "work.test"), "HTTPS new.test:8443");
  assert.equal(resolve("", "outside.test"), "DIRECT");
});

test("Draft rules are validated together and a stale window cannot overwrite another one", async () => {
  const client = env();
  await client.create();
  const before = await client.api("info");
  const item = { kind: "domain", name: "work.test", proxy: true };
  const draft = { defaultProxy: false, items: [item] };
  const result = await client.api("rules", { before, rules: draft });
  assert.deepEqual(result.rules, draft);
  const old = await client.api("settings", { before, rtc: "off", autoRegion: true });
  assert.match(old.error, /изменились/);
  assert.equal(old.current.rtc, before.rtc);
  for (const bad of [
    { ...item, name: "https://user:pass@work.test" },
    { ...item, name: "work.test." },
    { ...item, name: "localhost" },
    { ...item, kind: "windows" },
    { ...item, proxy: "true" },
  ]) {
    const data = await client.api("rules", { rules: { defaultProxy: true, items: [item, bad] } });
    assert.ok(data.error);
    assert.deepEqual((await client.api("info")).rules, draft);
  }
  const rejected = await client.api("start", {
    expected: {
      profile: result.profiles[0],
      defaultProxy: false,
      items: [],
      rtc: result.rtc,
      autoRegion: result.autoRegion,
    },
  });
  assert.match(rejected.error, /изменились/);
  assert.equal(client.proxy.current(), null);
});
