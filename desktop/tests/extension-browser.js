// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

/** @file Проверка реальных API MV3 и локальных вкладок в отдельном профиле Playwright. */
"use strict";

const assert = require("node:assert/strict");
const fs = require("node:fs");
const http = require("node:http");
const path = require("node:path");
const { chromium } = require("playwright");

const video = {
  state: "ready",
  country: "NL",
  zone: "Europe/Amsterdam",
  latitude: 52.37,
  longitude: 4.895,
  accuracy: 20000,
};
const work = {
  state: "ready",
  country: "JP",
  zone: "Asia/Tokyo",
  latitude: 35.67,
  longitude: 139.65,
  accuracy: 35000,
};

/**
 * Подготовить названия из зарезервированной зоны .test без обращения к поставщикам.
 * @param {?Object} region Текущий регион первой группы или остановка.
 * @returns {Object} Вымышленное сообщение моста.
 */
function packet(region) {
  return {
    state: "pending",
    browser: {
      version: 2,
      basis: "default",
      routes: [
        { name: "Остальной трафик", kind: "direct" },
        region ? { name: "Видео", kind: "vpn", region } : { name: "Видео", kind: "blocked" },
        { name: "Работа", kind: "proxy", region: work },
      ],
      domains: [
        ["video.test", 1, "YouTube"],
        ["files.video.test", 0, ""],
        ["work.test", 2, "ChatGPT"],
        ["private.files.video.test", 2, ""],
      ],
    },
  };
}

/**
 * Проверить содержимое страницы и заголовок реального запроса к локальному HTTP-серверу.
 * @param {Object} tab Вкладка тестового браузера.
 * @param {string} url Полный адрес страницы стенда.
 * @param {string} language Ожидаемая локаль.
 * @param {string} zone Ожидаемая зона.
 */
async function verifyPage(tab, url, language, zone) {
  await tab.goto(url, { waitUntil: "load" });
  const result = await tab.evaluate(() => ({
    header: document.body.textContent,
    language: navigator.language,
    zone: new Intl.DateTimeFormat().resolvedOptions().timeZone,
  }));
  assert.equal(result.language, language, "navigator.language at " + url);
  assert.equal(result.zone, zone, "timezone at " + url);
  assert.equal(result.header.split(",")[0], language, "Accept-Language at " + url);
}

/**
 * Сохранить только окно расширения с вымышленным маршрутом, если задан каталог.
 * @param {Object} popup Страница интерфейса расширения.
 * @param {string} label Название показанного состояния.
 */
async function capture(popup, label) {
  if (!process.env.RP_BROWSER_SHOTS) return;
  const folder = path.resolve(process.env.RP_BROWSER_SHOTS);
  fs.mkdirSync(folder, { recursive: true });
  await popup.locator("body").screenshot({ path: path.join(folder, label + ".png") });
}

/**
 * Запустить локальные проверки без регистрации Native Messaging и без личного профиля Chrome.
 * @param {string} extension Абсолютный путь одноразовой копии расширения.
 * @param {number} port Порт локального HTTP-стенда.
 */
async function checkBrowser(extension, port) {
  const context = await chromium.launchPersistentContext("", {
    channel: "chromium",
    headless: true,
    locale: "en-US",
    timezoneId: "UTC",
    args: [
      "--disable-extensions-except=" + extension,
      "--load-extension=" + extension,
      "--host-resolver-rules=MAP *.test 127.0.0.1",
    ],
  });
  const url = (host) => "http://" + host + ":" + port + "/";
  try {
    context.setDefaultTimeout(12000);
    const worker = context.serviceWorkers()[0] || (await context.waitForEvent("serviceworker"));
    const extensionUrl = new URL(worker.url());
    assert.match(extensionUrl.pathname, /worker\.js$/);
    const tab = await context.newPage();
    await verifyPage(tab, url("outside.test"), "en-US", "UTC");

    const apply = async (frame) =>
      worker.evaluate(async (value) => {
        receiveDesktopPacket(value);
        await queue;
        return status;
      }, frame);
    assert.equal(await apply(packet(video)), "ready");
    await verifyPage(tab, url("files.video.test"), "en-US", "UTC");
    await verifyPage(tab, url("private.files.video.test"), "ja-JP", "Asia/Tokyo");
    await verifyPage(tab, url("cdn.video.test"), "nl-NL", "Europe/Amsterdam");

    const popup = await context.newPage();
    await popup.goto(new URL("popup.html", extensionUrl).href);
    await tab.bringToFront();
    await popup.waitForFunction(() => document.getElementById("site").textContent === "cdn.video.test");
    assert.match(await popup.locator("#expected").innerText(), /Видео.*VPN/);
    await capture(popup, "chrome-video");

    assert.equal(await apply(packet(null)), "ready");
    await tab.waitForFunction(() => navigator.language === "en-US");
    await popup.waitForFunction(() => document.getElementById("title").textContent === "Маршрут остановлен");
    await capture(popup, "chrome-blocked");
    await verifyPage(tab, url("work.test"), "ja-JP", "Asia/Tokyo");
    await popup.waitForFunction(() => document.getElementById("site").textContent === "work.test");
    await capture(popup, "chrome-work");
    await apply({ state: "desktop_off" });
    await tab.waitForFunction(() => navigator.language === "en-US");
    await verifyPage(tab, url("work.test"), "en-US", "UTC");
    const count = await worker.evaluate(async () => [
      (await chrome.scripting.getRegisteredContentScripts()).length,
      (await chrome.declarativeNetRequest.getSessionRules()).length,
    ]);
    assert.deepEqual(count, [0, 0]);
    console.log(
      "Chromium MV3 passed: real DNR, isolated page scripts, popup, direct exceptions, stop and disconnect",
    );
  } finally {
    await context.close();
  }
}

/** Создать отдельную копию с заведомо тестовым именем канала. Локальная регистрация пользователя не нужна. */
async function main() {
  const work = path.resolve(__dirname, "../../build/feature/browser");
  fs.mkdirSync(work, { recursive: true });
  const temporary = fs.mkdtempDisposableSync(path.join(work, "test-extension-"));
  const server = http.createServer((request, response) => {
    response.setHeader("Content-Type", "text/html; charset=utf-8");
    response.setHeader("Cache-Control", "no-store");
    response.end(
      "<!doctype html><title>Local fixture</title><body>" +
        (request.headers["accept-language"] || "").replaceAll("<", "&lt;") +
        "</body>",
    );
  });
  try {
    fs.cpSync(path.resolve(__dirname, "../extension"), temporary.path, { recursive: true });
    const source = path.join(temporary.path, "worker.js");
    const text = fs.readFileSync(source, "utf8");
    const test = text.replace('"com.relativeproxy.region"', '"com.relativeproxy.fixture"');
    assert.notEqual(test, text, "Do not contact a registered desktop application");
    fs.writeFileSync(source, test);
    await new Promise((resolve) => server.listen(0, "127.0.0.1", resolve));
    await checkBrowser(temporary.path, server.address().port);
  } finally {
    server.close();
    if (path.dirname(fs.realpathSync(temporary.path)) === fs.realpathSync(work)) temporary.remove();
  }
}

main().catch((error) => {
  console.error(error);
  process.exitCode = 1;
});
