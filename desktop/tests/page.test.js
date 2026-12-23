// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

/** @file Изолированная проверка дат, языка и разрешений геолокации страницы. */
"use strict";
const vm = require("node:vm");
const fs = require("node:fs");
const path = require("node:path");
const test = require("node:test");
const assert = require("node:assert/strict");
const verify = require("./data");

/**
 * Прочитать скрипт расширения.
 * @param {string} name Имя файла.
 * @returns {string} Исходный текст.
 */
const source = (name) => fs.readFileSync(path.join(__dirname, "../extension", name), "utf8");

/**
 * Создать контексты страницы и расширения для проверки региона.
 * @param {Object} [options] Разрешения и доступность API.
 * @returns {Object} Управление тестовой страницей.
 */
function page({ permission = "granted", allow = true, secure = true, position = true } = {}) {
  const calls = { native: 0, request: 0 };
  const status = { state: permission };
  const document = new EventTarget();
  const navigator = {
    language: "en-GB",
    languages: ["en-GB", "en"],
    userAgent: "Browser",
    permissions: {
      /**
       * Вернуть состояние разрешения геолокации.
       * @returns {Promise<Object>} Разрешение тестового пользователя.
       */
      async query() {
        return status;
      },
    },
    geolocation: {
      /**
       * Смоделировать решение пользователя о доступе к датчикам.
       * @param {Function} success Обработчик разрешения.
       * @param {Function} error Обработчик отказа.
       */
      getCurrentPosition(success, error) {
        calls.native++;
        status.state = allow ? "granted" : "denied";
        if (!allow) return error({ code: 1 });
        success({ coords: { latitude: 0.1, longitude: 0.2 } });
      },

      /** Принять команду отмены наблюдения. */
      clearWatch() {},

      /** Подменить системное наблюдение за координатами. */
      watchPosition() {},
    },
  };
  const shared = { document, CustomEvent, clearTimeout, setTimeout, isSecureContext: secure };
  const main = vm.createContext({ ...shared, navigator });
  const isolated = vm.createContext({
    ...shared,
    navigator: { permissions: navigator.permissions },
    chrome: {
      runtime: {
        /**
         * Передать запрос координат тестовому расширению.
         * @param {Object} message Запрос изолированного скрипта.
         * @returns {Promise<?Object>} Координаты или отсутствие ответа.
         */
        async sendMessage(message) {
          assert.deepEqual(structuredClone(message), { type: "position" });
          calls.request++;
          return position ? { latitude: 52.37, longitude: 4.895, accuracy: 20000 } : null;
        },
      },
    },
  });

  /**
   * Выполнить выражение в тестовой странице.
   * @param {string} js Проверяемый код.
   * @returns {unknown} Результат выполнения.
   */
  const run = (js) => vm.runInContext(js, main, { timeout: 2000 });

  /**
   * Подключить настройки региона в тестовом документе.
   * @param {string} [country] Код страны.
   * @param {string} [zone] Часовой пояс.
   */
  function apply(country = "NL", zone = "Europe/Amsterdam") {
    vm.runInContext(source("position.js"), isolated);
    run(source("data/country/" + country + ".js"));
    run(source("data/zone/" + zone.replaceAll("/", "~") + ".js"));
    assert.equal(run(source("page-region.js")), true);
  }

  /** Восстановить исходные настройки тестового документа. */
  function stop() {
    for (const ctx of [main, isolated])
      vm.runInContext('globalThis[Symbol.for("relative.browser.remove")]?.()', ctx);
  }

  /**
   * Запросить геопозицию тестовой страницы.
   * @returns {Promise} Результат запроса координат.
   */
  const get = () =>
    new Promise((resolve, reject) => navigator.geolocation.getCurrentPosition(resolve, reject));
  return { run, apply, stop, navigator, get, calls };
}

test("No debugger permission, debugging calls, userScripts or evaluated site code in the extension", () => {
  const files = fs
    .readdirSync(path.join(__dirname, "../extension"))
    .filter((x) => x.endsWith(".js") || x === "manifest.json");
  const code = files.map(source).join("\n");
  assert.doesNotMatch(code, /\bdebugger\b|\buserScripts\b|Emulation\.|\beval\(|new Function\(/i);
  assert.doesNotMatch(source("page-region.js"), /chrome\.(storage|runtime)|credentials|\bfetch\(/);
  assert.doesNotMatch(source("position.js"), /chrome\.storage|\bfetch\(/);
});

test("Every local selector is a single fixed constant that matches its filename", verify);

test("Date, Intl and language defaults are local. Explicit locale, zone and UTC stay the same", () => {
  const { run, apply, navigator } = page();
  apply();
  assert.equal(navigator.language, "nl-NL");
  assert.deepEqual([...navigator.languages], ["nl-NL", "nl"]);
  assert.equal(navigator.userAgent, "Browser");
  assert.equal(run("Intl.DateTimeFormat().resolvedOptions().timeZone"), "Europe/Amsterdam");
  assert.equal(run("new Intl.DateTimeFormat().resolvedOptions().locale"), "nl-NL");
  assert.equal(run("Intl.NumberFormat().resolvedOptions().locale"), "nl-NL");
  assert.equal(run("(10.2).toLocaleString()"), "10,2");
  assert.equal(
    run('new Intl.DateTimeFormat("fr-FR",{timeZone:"Asia/Tokyo"}).resolvedOptions().timeZone'),
    "Asia/Tokyo",
  );
  assert.equal(run('new Intl.DateTimeFormat("fr-FR").resolvedOptions().locale'), "fr-FR");
  assert.equal(run("new Date(0).toISOString()"), "1970-01-01T00:00:00.000Z");
  assert.equal(run("Date.UTC(2025,0,1)"), Date.UTC(2025, 0, 1));
  assert.equal(run('Date.parse("2025-03-08")'), Date.parse("2025-03-08"));
  assert.equal(run('Date.parse("2025-01-30T09:00:00-03:00")'), Date.parse("2025-01-30T12:00:00Z"));
  assert.match(run("Date()"), /GMT[+]0[12]00/);
  assert.equal(run("new Date() instanceof Date"), true);
  assert.equal(run("new Date().constructor === Date"), true);
  assert.equal(run("Number.isNaN(new Date(NaN).getTimezoneOffset())"), true);
  assert.equal(run("new Date(NaN).toString()"), "Invalid Date");
});

test("Time getters, local constructors, setters and strings follow Amsterdam summer and winter offsets", () => {
  const { run, apply } = page();
  apply();
  assert.equal(run('new Date("2026-07-12T23:15:00Z").getHours()'), 1);
  assert.equal(run('new Date("2026-07-12T23:15:00Z").getDate()'), 13);
  assert.equal(run('new Date("2026-07-12T23:15:00Z").getUTCHours()'), 23);
  assert.equal(run('new Date("2026-07-12T23:15:00Z").getTimezoneOffset()'), -120);
  assert.equal(run('new Date("2026-01-12T23:15:00Z").getTimezoneOffset()'), -60);
  assert.equal(run("new Date(2026,6,13,1,15).toISOString()"), "2026-07-12T23:15:00.000Z");
  assert.equal(run('new Date("2026-07-13T01:15").toISOString()'), "2026-07-12T23:15:00.000Z");
  assert.equal(run('new Date("2026-07-12T23:15Z").toLocaleTimeString("en-GB")'), "01:15:00");
  assert.equal(run('new Date("2026-07-12T23:15Z").toLocaleTimeString("en-GB",{timeZone:"UTC"})'), "23:15:00");
  assert.match(run('new Date("2026-07-12T23:15Z").toString()'), /^Mon Jul 13 2026 01:15:00 GMT\+0200/);
  assert.equal(
    run('new Date(new Date("2026-07-12T23:15Z").setHours(6)).toISOString()'),
    "2026-07-13T04:15:00.000Z",
  );
});

test("Spring gap and fall overlap in New York, fractional offsets and UTC", () => {
  const { run, apply } = page();
  apply("US", "America/New_York");
  assert.equal(run("new Date(2026,2,8,2,30).toISOString()"), "2026-03-08T07:30:00.000Z");
  assert.equal(run("new Date(2026,10,1,1,30).toISOString()"), "2026-11-01T05:30:00.000Z");
  assert.equal(run('new Date("2026-03-08T07:00Z").getTimezoneOffset()'), 240);
  assert.equal(run('new Date("2026-03-08T06:59Z").getTimezoneOffset()'), 300);
  apply("IN", "Asia/Kolkata");
  assert.equal(run('new Date("2026-07-12T00:00Z").getTimezoneOffset()'), -330);
  apply("NP", "Asia/Kathmandu");
  assert.equal(run('new Date("2026-07-12T00:00Z").getTimezoneOffset()'), -345);
  apply("GB", "UTC");
  assert.equal(run("new Date().getTimezoneOffset()"), 0);
});

test("Changing region repeatedly does not wrap previous settings and stopping restores the original APIs", () => {
  const { run, apply, stop, navigator } = page();
  run(
    "var before=[Date,Date.parse,Date.prototype.getMonth,Intl.DateTimeFormat,navigator.geolocation.getCurrentPosition]",
  );
  apply();
  apply("JP", "Asia/Tokyo");
  assert.equal(navigator.language, "ja-JP");
  assert.equal(run('new Date("2026-01-01T20:32Z").getHours()'), 5);
  stop();
  assert.equal(navigator.language, "en-GB");
  assert.equal(
    run(
      "before.every((f,i)=>f===[Date,Date.parse,Date.prototype.getMonth,Intl.DateTimeFormat,navigator.geolocation.getCurrentPosition][i])",
    ),
    true,
  );
});

test("GeoIP is returned after consent. Device coordinates are disregarded", async () => {
  for (const permission of ["granted", "prompt"]) {
    const { apply, get, calls } = page({ permission });
    apply();
    const result = await get();
    assert.equal(result.coords.latitude, 52.37);
    assert.equal(result.coords.longitude, 4.895);
    assert.equal(result.coords.accuracy, 20000);
    assert.equal(calls.native, permission === "granted" ? 0 : 1);
    assert.equal(calls.request, 1);
  }
});

test("Denied prompt, existing denial and insecure contexts never request coordinates from the extension", async () => {
  for (const config of [
    { permission: "denied" },
    { permission: "prompt", allow: false },
    { secure: false },
  ]) {
    const { apply, get, calls } = page(config);
    apply();
    await assert.rejects(get(), (e) => e.code === 1);
    assert.equal(calls.request, 0);
  }
});

test("Unavailable location and cancelled watch never fall back to real coordinates", async () => {
  const { apply, get, calls, navigator } = page({ position: false });
  apply();
  await assert.rejects(get(), (e) => e.code === 2);
  assert.equal(calls.native, 0);
  const id = navigator.geolocation.watchPosition(
    () => assert.fail(),
    () => assert.fail(),
  );
  assert.ok(Number.isInteger(id) && id > 0);
  navigator.geolocation.clearWatch(id);
  await new Promise((resolve) => setImmediate(resolve));
  assert.equal(calls.request, 1);
});
