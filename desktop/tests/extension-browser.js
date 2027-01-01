// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

/** @file Проверка реальных API MV3 и локальных вкладок в отдельном профиле Playwright. */
"use strict";

const assert = require("node:assert/strict");
const fs = require("node:fs");
const http = require("node:http");
const path = require("node:path");
const { chromium } = require("playwright");
const { desktopFrames, categoryFrames } = require("./browser-frames");
const { verifyEditor } = require("./popup-editor");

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
        {
          name: "Видео",
          badge: { key: "C".repeat(32), icon: "circle-play", color: "red" },
          ...(region ? { kind: "vpn", region, latencyMs: 34 } : { kind: "blocked" }),
        },
        { name: "Работа", kind: "proxy", region: work, latencyMs: 71 },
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
 * @returns {Promise<void>} Подтверждение совпадения страницы и сетевого запроса.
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
 * @returns {Promise<void>} Завершение сохранения или пропуск без заданного каталога.
 */
async function capture(popup, label) {
  if (!process.env.RP_BROWSER_SHOTS) return;
  const folder = path.resolve(process.env.RP_BROWSER_SHOTS);
  fs.mkdirSync(folder, { recursive: true });
  await popup.mouse.move(0, 0);
  const options = { path: path.join(folder, label + ".png"), animations: "disabled" };
  await popup.locator("body").screenshot(options);
}

/**
 * Дождаться ответа Chrome о недоступности тестового моста до подачи синтетических пакетов.
 * Поздний разрыв по правилам рабочего клиента отменяет даже корректный регион.
 * @param {Object} worker Фоновый обработчик временной копии расширения.
 * @returns {Promise<void>} Подтверждение отсутствия канала и прежних регистраций.
 */
async function verifyDisconnected(worker) {
  const snapshot = await worker.evaluate(async () => {
    const connecting = Boolean(port);
    while (port) {
      await new Promise((resolve, reject) => {
        const deadline = setTimeout(() => reject(new Error("Native disconnect timeout")), 12000);
        port.onDisconnect.addListener(() => {
          clearTimeout(deadline);
          resolve();
        });
      });
    }
    await queue;
    return {
      connecting,
      status,
      scripts: (await chrome.scripting.getRegisteredContentScripts()).length,
      rules: (await chrome.declarativeNetRequest.getSessionRules()).length,
    };
  });
  assert.equal(snapshot.status, "unlinked");
  assert.equal(snapshot.scripts, 0);
  assert.equal(snapshot.rules, 0);
  console.log("Test native host disconnected, pending at check:", snapshot.connecting);
}

/**
 * Применить пакет и получить итог после завершения всех изменений Chrome.
 * @param {Object} worker Фоновый обработчик временной копии.
 * @param {Object} frame Сообщение тестового моста.
 * @returns {Promise<string>} Состояние после применения таблицы правил.
 */
async function applyPacket(worker, frame) {
  return worker.evaluate(async (value) => {
    receiveDesktopPacket(value);
    await queue;
    return status;
  }, frame);
}

/**
 * Передать кадры тестового процесса .NET обработчику расширения в порядке получения.
 * @param {Object} worker Фоновый обработчик временной копии.
 * @param {Object} tab Вкладка локального HTTP-стенда.
 * @param {Function} url Построение адреса локального сайта по имени.
 * @returns {Promise<void>} Подтверждение разбора кадров, назначения сайта и отзыва региона.
 */
async function verifyDesktopFrames(worker, tab, url) {
  for (const large of [false, true]) {
    const frames = desktopFrames(large);
    for (const frame of frames.slice(0, -1)) {
      assert.equal(await applyPacket(worker, frame), "pending");
      await verifyPage(tab, url("edge.catalog-1849.large.example"), "en-US", "UTC");
    }
    assert.equal(await applyPacket(worker, frames.at(-1)), "ready");
    const statuses = await worker.evaluate(() => {
      const statusFor = (name) => popupStatus("https://" + name + "/");
      return {
        video: statusFor("r1.googlevideo.com"),
        chat: statusFor("irc-ws.chat.twitch.tv"),
        direct: statusFor("files.youtube.com"),
        work: statusFor("chatgpt.com"),
        nested: statusFor("private.files.youtube.com"),
        similar: statusFor("notyoutube.com"),
      };
    });
    assert.equal(statuses.video.country, "NL");
    assert.equal(statuses.chat.country, "NL");
    assert.equal(statuses.direct.status, "bypass");
    assert.equal(statuses.work.country, "JP");
    assert.equal(statuses.nested.country, "JP");
    assert.equal(statuses.similar.status, "bypass");
    if (large) {
      await verifyPage(tab, url("edge.catalog-1849.large.example"), "nl-NL", "Europe/Amsterdam");
      await verifyPage(tab, url("outside.large.example"), "en-US", "UTC");
    }
    assert.equal(await applyPacket(worker, { state: "desktop_off" }), "desktop_off");
    await verifyPage(tab, url("edge.catalog-1849.large.example"), "en-US", "UTC");
    console.log("Desktop to Chromium passed, frames:", frames.length);
  }
}

/**
 * Проверить настройки VPN и их очистку при переходе к прямому исключению.
 * @param {Object} tab Вкладка с тестовым сайтом.
 * @param {Object} popup Окно управления расширением.
 * @param {Function} url Построение адреса локального сайта по имени.
 * @returns {Promise<void>} Завершение проверок вкладки и панели.
 */
async function verifyManyHosts(worker, tab, url) {
  for (const size of [1000, 1001]) {
    const frame = packet(video);
    frame.browser.version = 3;
    frame.browser.domains = Array.from({ length: size }, (_, index) => [
      "item" + index + ".edge.test",
      1,
      "Video",
      "full",
    ]);
    assert.equal(await applyPacket(worker, frame), "ready");
    const site = "item" + (size - 1) + ".edge.test";
    await verifyPage(tab, url(site), "nl-NL", "Europe/Amsterdam");
    await verifyPage(tab, url("child." + site), "en-US", "UTC");
    await verifyPage(tab, url("other.edge.test"), "en-US", "UTC");
    const preview = await worker.evaluate(
      (host) => [host, "child." + host].map((name) => popupStatus("https://" + name).status),
      site,
    );
    assert.deepEqual(preview, ["ready", "bypass"]);
  }
  if (process.env.REGION_TEST_DLL) {
    const frames = categoryFrames();
    for (const frame of frames.slice(0, -1)) assert.equal(await applyPacket(worker, frame), "pending");
    assert.equal(await applyPacket(worker, frames.at(-1)), "ready");
    const counts = await worker.evaluate(async () => {
      const rules = await chrome.declarativeNetRequest.getSessionRules();
      const regex = rules.filter((rule) => rule.condition.regexFilter);
      return [
        rules.length,
        regex.length,
        regex.reduce((sum, rule) => sum + rule.condition.requestDomains.length, 0),
      ];
    });
    assert.equal(counts[2], 1044);
    assert.ok(counts[1] < 1000);
    console.log("V2Fly categories: rules, regex, exact hosts", counts);
  }
  assert.equal(await applyPacket(worker, packet(video)), "ready");
  await verifyPage(tab, url("item0.edge.test"), "en-US", "UTC");
}

async function verifyCatalog(worker, tab, popup, url) {
  await tab.bringToFront();
  if (process.env.REGION_TEST_DLL) {
    for (const frame of desktopFrames(false, true)) assert.equal(await applyPacket(worker, frame), "ready");
    await verifyPage(tab, url("only.edge.test"), "nl-NL", "Europe/Amsterdam");
    await popup.waitForFunction(() => document.getElementById("site").textContent === "only.edge.test");
    await capture(popup, "chrome-catalog");
    await verifyPage(tab, url("sub.only.edge.test"), "en-US", "UTC");
  }
  const exact = packet(video);
  exact.browser.version = 3;
  exact.browser.domains = [
    ["video.test", 1, "Video", "domain"],
    ["one.video.test", 0, "", "full"],
    ["paid.video.test", 2, "Work", "full"],
  ];
  assert.equal(await applyPacket(worker, exact), "ready");
  await verifyPage(tab, url("one.video.test"), "en-US", "UTC");
  await verifyPage(tab, url("child.one.video.test"), "nl-NL", "Europe/Amsterdam");
  await verifyPage(tab, url("paid.video.test"), "ja-JP", "Asia/Tokyo");
  await verifyPage(tab, url("child.paid.video.test"), "nl-NL", "Europe/Amsterdam");
  assert.equal(await applyPacket(worker, packet(video)), "ready");
  await verifyPage(tab, url("cdn.video.test"), "nl-NL", "Europe/Amsterdam");
}

/** Проверить ручной выбор, отмену и возврат к оформлению из приложения. */
async function verifyBadgeEditor(popup) {
  const click = (id) => popup.evaluate((key) => document.getElementById(key).click(), id);
  const badge = popup.locator("#route .icon");
  assert.equal(await badge.getAttribute("data-icon"), "circle-play");
  await click("editBadge");
  await popup.locator("#badgeEditor").waitFor({ state: "visible" });
  assert.equal(await popup.locator("#badgeIcons button").count(), 64);
  assert.equal(await popup.locator("#badgeColors button").count(), 12);
  await capture(popup, "chrome-group-style");
  await popup.evaluate(() => {
    const search = document.getElementById("badgeSearch");
    search.value = "ракет";
    search.dispatchEvent(new Event("input"));
    document.querySelector('#badgeIcons [value="rocket"]').click();
    document.querySelector('#badgeColors [value="mint"]').click();
  });
  assert.equal(await popup.locator("#badgeIcons button:not([hidden])").count(), 1);
  assert.equal(await popup.locator("#badgePreview").getAttribute("data-icon"), "rocket");
  await click("badgeSave");
  assert.equal(await badge.getAttribute("data-color"), "mint");
  await click("editBadge");
  await click("badgeReset");
  await popup.evaluate(() => document.querySelector("#badgeEditor [data-close]").click());
  assert.equal(await badge.getAttribute("data-icon"), "rocket");
  await click("editBadge");
  await click("badgeReset");
  await click("badgeSave");
  assert.equal(await badge.getAttribute("data-icon"), "circle-play");
  assert.equal(await badge.getAttribute("data-color"), "red");
}

/** Проверить, что появление прокрутки не меняет переносы текста и запрошенную высоту popup. */
async function verifyTabLayout(popup) {
  const [expanded, compact, restored] = await popup.evaluate(async () => {
    await document.fonts.ready;
    const panel = document.getElementById("tabPanel");
    const page = panel.querySelector(".page");
    const measure = (height) => {
      panel.style.maxHeight = height + "px";
      return {
        scrolls: page.scrollHeight > page.clientHeight,
        layout: [page.clientWidth, page.scrollHeight, document.getElementById("comparison").offsetTop],
      };
    };
    try {
      return [measure(800), measure(300), measure(800)];
    } finally {
      panel.style.removeProperty("max-height");
    }
  });
  assert.ok(!expanded.scrolls && compact.scrolls);
  assert.deepEqual(compact.layout, expanded.layout);
  assert.deepEqual(restored, expanded);
}

async function verifyDirectException(tab, popup, url) {
  await tab.bringToFront();
  await popup.waitForFunction(() => document.getElementById("site").textContent === "cdn.video.test");
  assert.match(await popup.locator("#expected").innerText(), /Видео.*VPN/);
  assert.equal(await popup.locator("#title").innerText(), "Нидерланды");
  assert.equal(await popup.locator("#zone").innerText(), "Europe/Amsterdam");
  assert.equal(await popup.locator("#latency").innerText(), "34 мс");
  const layout = await popup.evaluate(async () => {
    await document.fonts.ready;
    const node = document.getElementById("expected");
    return [
      getComputedStyle(node).fontSize,
      document.fonts.check("bold 14px Inter", "Сервер"),
      document.getElementById("home").scrollWidth <= document.body.clientWidth,
    ];
  });
  assert.deepEqual(layout, ["14px", true, true]);
  await capture(popup, "chrome-video");
  await popup.evaluate(() => document.getElementById("route").click());
  await popup.locator("#sitePanel").waitFor({ state: "visible" });
  assert.equal(await popup.locator("#hostLabel").innerText(), "cdn.video.test");
  assert.match(await popup.locator("#ruleReason").innerText(), /video.test/);
  await capture(popup, "chrome-route");
  await verifyBadgeEditor(popup);
  await popup.evaluate(() => document.getElementById("sitePanel").close());
  await tab.bringToFront();
  await popup.evaluate(() => document.getElementById("check").click());
  await popup.waitForFunction(() => document.getElementById("result").dataset.ok === "true");
  assert.match(await popup.locator("#zoneActual").innerText(), /Europe\/Amsterdam/);
  await verifyTabLayout(popup);
  await capture(popup, "chrome-comparison");
  await popup.evaluate(() => document.getElementById("tabPanel").close());
  await verifyPage(tab, url("files.video.test"), "en-US", "UTC");
  await popup.waitForFunction(() => document.getElementById("site").textContent === "files.video.test");
  assert.equal(await popup.locator("#flag").isVisible(), false);
  assert.equal(await popup.locator("#country").textContent(), "");
  assert.equal(await popup.locator("#actions").isVisible(), false);
  await capture(popup, "chrome-direct");
  await verifyPage(tab, url("cdn.video.test"), "nl-NL", "Europe/Amsterdam");
}

/** Проверить домены реального вложенного документа и черновик на локальном стенде. */
async function verifyTabDomains(worker, tab, popup, url) {
  await tab.bringToFront();
  await tab.evaluate((src) => new Promise((resolve) => {
    const frame = document.createElement("iframe");
    frame.onload = () => resolve();
    frame.src = src;
    document.body.append(frame);
  }), url("work.test") + "embedded?test=private");
  const child = tab.frames().find((frame) => frame.url().startsWith(url("work.test")));
  await child.evaluate((src) => fetch(src, { mode: "no-cors" }).then(() => true),
    url("files.video.test") + "logo?ignored=1");
  const click = (selector) => popup.evaluate((key) => document.querySelector(key).click(), selector);
  // В профиле Playwright нет зарегистрированного приложения. Подменяем только локальный ответ.
  await worker.evaluate(() => {
    canInspect = canDomains = true;
    port = {
      postMessage(query) {
        if (query.domains === "lookup") {
          finishInspection("ok", query.hosts.map((host) => host === "work.test"
            ? { id: "widget", name: "Widget", count: 6, apps: 0 } : null));
        } else {
          globalThis.testPreview = query;
          finishInspection("opened");
        }
      },
    };
  });
  try {
    await popup.waitForFunction(() => profile?.site === "cdn.video.test" && profile.canInspect);
    await click("#check");
    await popup.waitForFunction(() => document.getElementById("domainSummary").textContent.includes("другой выход"));
    await click("#tabDomains");
    await popup.locator("#domainRows .different").waitFor();
    const closeIcon = popup.locator("#domainPanel [data-close] svg");
    assert.ok(await closeIcon.isVisible());
    const cross = await closeIcon.evaluate((svg) => {
      const paths = [...svg.querySelectorAll("path")];
      return [[8, 8], [16, 8], [8, 16], [16, 16]].every(([x, y]) =>
        paths.some((path) => path.isPointInStroke(new DOMPoint(x, y))));
    });
    assert.ok(cross, "Tab domains close icon has both diagonals");
    await capture(popup, "chrome-domains");
    const rows = await popup.locator("#domainRows").innerText();
    assert.match(rows, /Widget/);
    assert.match(rows, /files\.video\.test/);
    assert.doesNotMatch(rows, /private|ignored|embedded/);
    await click("#domainRows .line");
    assert.match(await popup.locator("#domainTitle").innerText(), /Widget/);
    await click("#domainRows .card.check input");
    await click("#domainApply");
    await popup.waitForFunction(() => document.getElementById("domainNote").textContent.includes("Откройте Desktop"));
    assert.deepEqual(await worker.evaluate(() => globalThis.testPreview), {
      domains: "preview", site: "cdn.video.test", hosts: ["work.test"], service: "widget",
    });
    await click("#domainPanel [data-close]");
  } finally {
    await worker.evaluate(() => {
      canInspect = canDomains = false;
      port = null;
      delete globalThis.testPreview;
    });
  }
}

/**
 * При остановке видео рабочий маршрут остаётся доступным в той же вкладке.
 * @param {Object} worker Служба проверяемого расширения.
 * @param {Object} tab Вкладка с тестовым сайтом.
 * @param {Object} popup Окно управления расширением.
 * @param {Function} url Построение адреса локального сайта по имени.
 * @returns {Promise<void>} Завершение проверок вкладки и панели.
 */
async function verifyStoppedRoute(worker, tab, popup, url) {
  assert.equal(await applyPacket(worker, packet(null)), "ready");
  await tab.waitForFunction(() => navigator.language === "en-US");
  await popup.waitForFunction(() => document.getElementById("title").textContent === "Маршрут остановлен");
  assert.equal(await popup.locator("#flag").isVisible(), false);
  assert.equal(await popup.locator("#country").textContent(), "");
  assert.equal(await popup.locator("#zone").textContent(), "");
  await capture(popup, "chrome-blocked");
  await verifyPage(tab, url("work.test"), "ja-JP", "Asia/Tokyo");
  await popup.waitForFunction(() => document.getElementById("site").textContent === "work.test");
  await capture(popup, "chrome-work");
}

/**
 * Проверить отзыв регистраций и сброс уже открытой страницы при потере связи.
 * @param {Object} worker Служба проверяемого расширения.
 * @param {Object} tab Вкладка с тестовым сайтом.
 * @param {Object} popup Окно управления расширением.
 * @param {Function} url Построение адреса локального сайта по имени.
 * @returns {Promise<void>} Завершение проверок вкладки и панели.
 */
async function verifyCleanup(worker, tab, popup, url) {
  assert.equal(await applyPacket(worker, { state: "desktop_off" }), "desktop_off");
  await tab.waitForFunction(() => navigator.language === "en-US");
  await verifyPage(tab, url("work.test"), "en-US", "UTC");
  const count = await worker.evaluate(async () => [
    (await chrome.scripting.getRegisteredContentScripts()).length,
    (await chrome.declarativeNetRequest.getSessionRules()).length,
  ]);
  assert.deepEqual(count, [0, 0]);

  // Потеря связи при активных правилах должна убрать и регистрации, и изменения открытой вкладки.
  assert.equal(await applyPacket(worker, packet(video)), "ready");
  await tab.waitForFunction(() => navigator.language === "ja-JP");
  await worker.evaluate(() => connect());
  await verifyDisconnected(worker);
  await tab.waitForFunction(() => navigator.language === "en-US");
  await verifyPage(tab, url("work.test"), "en-US", "UTC");
  await popup.locator("#retry").waitFor({ state: "visible" });
  assert.equal(await popup.locator("#expected").textContent(), "");
  await capture(popup, "chrome-unlinked");
}

/**
 * Проверить смену региона в загруженных документах с разными правилами и после навигации.
 * @param {Object} worker Служба временного расширения.
 * @param {Object} tab Вкладка без активной эмуляции.
 * @param {Function} url Адрес сайта на локальном стенде.
 * @returns {Promise<void>} Подтверждение выбора для фреймов, страницы и заголовков.
 */
async function verifyScopedRegion(worker, tab, url) {
  await verifyPage(tab, url("outside.test"), "en-US", "UTC");
  await tab.evaluate(
    (sources) => {
      return Promise.all(
        sources.map(
          (source) =>
            new Promise((resolve) => {
              const frame = document.createElement("iframe");
              frame.onload = () => resolve();
              frame.src = source;
              document.body.append(frame);
            }),
        ),
      );
    },
    [url("work.test"), url("direct.work.test")],
  );
  const frames = [tab, tab.frame({ url: url("work.test") }), tab.frame({ url: url("direct.work.test") })];
  const locale = () =>
    Promise.all(
      frames.map((frame) =>
        frame.evaluate(() => [navigator.language, new Intl.DateTimeFormat().resolvedOptions().timeZone]),
      ),
    );
  const normal = ["en-US", "UTC"];
  for (const region of [video, work, null]) {
    await worker.evaluate(async (value) => {
      standalone = true;
      const scope = desktopRoutes.soloPolicy({
        autoRegion: true,
        rules: {
          defaultProxy: false,
          items: [
            { kind: "domain", name: "work.test", proxy: true },
            { kind: "domain", name: "direct.work.test", proxy: false },
          ],
        },
      });
      select(value ? "ready" : "standby", value && validateRegion(value, scope));
      await queue;
    }, region);
    const expected =
      region === video ? ["nl-NL", video.zone] : region === work ? ["ja-JP", work.zone] : normal;
    assert.deepEqual(await locale(), [normal, expected, normal]);
    if (region) {
      const page = await tab.context().newPage();
      await verifyPage(page, url("new.work.test"), ...expected);
      await verifyPage(page, url("direct.work.test"), ...normal);
      await page.close();
    }
  }
}

/**
 * Запустить локальные проверки без регистрации Native Messaging и без личного профиля Chrome.
 * @param {string} extension Абсолютный путь одноразовой копии расширения.
 * @param {number} port Порт локального HTTP-стенда.
 * @returns {Promise<void>} Завершение проверки и закрытие временного профиля.
 */
async function checkBrowser(extension, port) {
  const context = await chromium.launchPersistentContext("", {
    channel: "chromium",
    headless: true,
    ignoreDefaultArgs: ["--hide-scrollbars"],
    locale: "en-US",
    timezoneId: "UTC",
    args: [
      "--disable-extensions-except=" + extension,
      "--load-extension=" + extension,
      "--host-resolver-rules=MAP *.test 127.0.0.1, MAP *.large.example 127.0.0.1",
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

    await verifyDisconnected(worker);
    if (process.env.REGION_TEST_DLL) await verifyDesktopFrames(worker, tab, url);
    assert.equal(await applyPacket(worker, packet(video)), "ready");
    await verifyPage(tab, url("files.video.test"), "en-US", "UTC");
    await verifyPage(tab, url("private.files.video.test"), "ja-JP", "Asia/Tokyo");
    await verifyPage(tab, url("cdn.video.test"), "nl-NL", "Europe/Amsterdam");

    const popup = await context.newPage();
    await popup.goto(new URL("popup.html", extensionUrl).href);
    await verifyManyHosts(worker, tab, url);
    await verifyCatalog(worker, tab, popup, url);
    await verifyDirectException(tab, popup, url);
    await verifyTabDomains(worker, tab, popup, url);
    await verifyStoppedRoute(worker, tab, popup, url);
    await verifyCleanup(worker, tab, popup, url);
    await popup.close();
    await verifyScopedRegion(worker, tab, url);
    await verifyEditor(context, extension, capture);
    console.log(
      "Chromium MV3 passed: real DNR, isolated page scripts, popup, direct exceptions, stop and disconnect",
    );
  } finally {
    await context.close();
  }
}

/**
 * Создать отдельную копию с заведомо тестовым именем канала.
 * @returns {Promise<void>} Завершение проверки и удаление одноразовой копии.
 */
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
