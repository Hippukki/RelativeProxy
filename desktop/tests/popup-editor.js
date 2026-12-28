// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

/** @file Проверка самостоятельного редактора с вымышленными ответами API в отдельной локальной странице. */
"use strict";

const assert = require("node:assert/strict");
const path = require("node:path");
const { pathToFileURL } = require("node:url");

/** Предоставить только локальной странице состояние без доступа к разрешениям настоящего расширения. */
function installFixture() {
  if (location.protocol !== "file:") return;
  const settings = {
    mode: "desktop",
    profiles: [],
    active: 0,
    enabled: false,
    autoRegion: false,
    rtc: "udp",
    rules: { defaultProxy: true, items: [] },
  };
  let granted = false;

  /**
   * Возвращать панели только публичные свойства профиля, как в ответе фонового процесса.
   * @param {Object} message Команда тестового клиента.
   * @returns {Object} Новый снимок формы или состояние маршрута.
   */
  function apply(message) {
    if (message.type !== "solo") {
      const status = settings.mode === "desktop" ? "unlinked" : settings.enabled ? "proxy" : "standby";
      return { status, supportsRuleDrafts: !window.oldWorker };
    }
    switch (message.command) {
      case "mode":
        settings.mode = message.mode;
        break;
      case "save": {
        const { name, host, port, scheme } = message.value;
        if (!name || !host || !port) return { error: "Заполните профиль." };
        settings.profiles = [
          { name, host, port, scheme },
          { name: "Второй", host: "second.example", port: 443, scheme: "https" },
        ];
        break;
      }
      case "choose":
        settings.active = message.index;
        break;
      case "rules":
        settings.rules = structuredClone(message.rules);
        break;
      case "domain":
        settings.rules.items = settings.rules.items.filter((item) => item.name !== message.name);
        if (!message.remove)
          settings.rules.items.push({ kind: "domain", name: message.name, proxy: message.proxy });
        break;
      case "settings":
        settings.rtc = message.rtc;
        settings.autoRegion = message.autoRegion;
        break;
      case "start":
      case "stop":
        settings.enabled = message.command === "start";
        break;
      case "remove":
        settings.profiles = [];
        break;
    }
    return structuredClone(settings);
  }

  window.chrome.runtime = {
    getManifest: () => ({ version: "0.7.0", optional_permissions: ["privacy"] }),
    sendMessage: async (message) => apply(message),
  };
  window.chrome.tabs = {
    query: async () => [{ id: 1, url: "https://work.example/private/path?hidden=1" }],
  };
  window.chrome.storage = {
    onChanged: {
      /** Изменения хранилища в локальном режиме не возникают. */
      addListener() {},
    },
  };
  window.chrome.permissions = {
    /**
     * Дать возможность проверить отказ и повторное включение без реального запроса разрешений.
     * @returns {Promise<boolean>} Разрешение только со второй попытки.
     */
    async request() {
      const wasGranted = granted;
      granted = true;
      return wasGranted;
    },
  };
}

/**
 * Убедиться, что ни контент, ни длинные названия не требуют горизонтальной прокрутки.
 * @param {Object} popup Страница с открытым редактором.
 * @returns {Promise<void>} Подтверждение размеров.
 */
async function checkWidth(popup) {
  const size = await popup.evaluate(() => ({
    outer: document.documentElement.scrollWidth,
    viewport: window.innerWidth,
    body: document.body.clientWidth,
    content: document.body.scrollWidth,
  }));
  assert.ok(size.outer <= size.viewport && size.content <= size.body, JSON.stringify(size));
}

/**
 * Проверить размер, передаваемый Chrome, включая смену формы в уже уменьшенном popup.
 * @param {Object} popup Страница расширения.
 * @returns {Promise<number>} Высота содержимого с учётом ограничения popup.
 */
async function checkHeight(popup) {
  const size = await popup.evaluate(async () => {
    await document.fonts.ready;
    await new Promise((resolve) => requestAnimationFrame(() => requestAnimationFrame(resolve)));
    const panel = document.querySelector("dialog[open]");
    const content = panel
      ? panel.querySelector("header").offsetHeight +
        panel.querySelector(".page").scrollHeight +
        panel.querySelector(".buttons").offsetHeight
      : document.querySelector("#home").scrollHeight;
    return {
      content,
      height: document.body.offsetHeight,
      viewport: window.innerHeight,
      panel: panel?.offsetHeight,
    };
  });
  assert.ok(Math.abs(size.height - Math.min(size.content, 596)) <= 2, JSON.stringify(size));
  if (size.panel) assert.ok(Math.abs(size.panel - Math.min(size.height, size.viewport)) <= 2, JSON.stringify(size));
  return size.height;
}

/**
 * Сохранить вымышленный профиль и отменить повторное редактирование с клавиатуры.
 * @param {Object} popup Изолированная страница расширения.
 * @param {Function} capture Сохранение снимка по запросу.
 * @returns {Promise<void>} Успешная проверка очистки формы.
 */
async function checkEditor(popup, capture) {
  await popup.locator("#solo").click();
  await popup.locator("#error").waitFor({ state: "visible" });
  assert.equal(await popup.locator("#standalone").isVisible(), false);
  await popup.locator("#solo").click();
  await popup.locator("#name").waitFor({ state: "visible" });
  assert.equal(await popup.locator("#login").getAttribute("type"), "password");
  assert.equal(await popup.locator("#password").getAttribute("type"), "password");
  await checkWidth(popup);
  assert.ok((await checkHeight(popup)) < 596);
  assert.ok(await popup.locator("#https").isChecked());
  await capture(popup, "chrome-editor");
  await popup.locator("#save").click();
  await popup.locator("#editor .alert").waitFor({ state: "visible" });
  await checkHeight(popup);
  await popup.locator("#http").check();
  assert.match(await popup.locator("#tip").innerText(), /без шифрования/);
  await popup.locator("#http").press("ArrowLeft");
  assert.ok(await popup.locator("#https").isChecked());
  await popup.locator("#name").fill("Рабочий");
  await popup.locator("#host").fill("proxy.example");
  await popup.locator("#port").fill("8443");
  await popup.locator("#login").fill("fixture-user");
  await popup.locator("#password").fill("fixture-password");
  await popup.locator("#password").press("Enter");
  await popup.locator("#editor").waitFor({ state: "hidden" });
  await popup.locator("#controls").waitFor({ state: "visible" });
  await popup.locator("#edit").click();
  assert.equal(await popup.locator("#login").inputValue(), "");
  assert.equal(await popup.locator("#password").inputValue(), "");
  assert.ok(await popup.locator("#https").isChecked());
  await capture(popup, "chrome-edit");
  await popup.locator("#name").fill("Временная правка");
  await popup.locator("#name").press("Escape");
  await popup.locator("#editor").waitFor({ state: "hidden" });
  assert.equal(await popup.locator("#profiles option").first().innerText(), "Рабочий");
  assert.equal(await popup.locator("#controls").isVisible(), true);
}

/**
 * Проверить длинный домен, выбор маршрута и удаление правила при ширине 320 пикселей.
 * @param {Object} popup Изолированная страница расширения.
 * @param {Function} capture Сохранение иллюстрации для локального просмотра.
 * @returns {Promise<void>} Проверка переключения и удаления правил.
 */
async function checkRules(popup, capture) {
  await popup.evaluate(() => (window.oldWorker = true));
  await popup.locator("#reloadHint").waitFor({ state: "visible" });
  await popup.locator("#routing").click();
  assert.equal(await popup.locator("#ruleEditor").isVisible(), false);
  await popup.evaluate(() => (window.oldWorker = false));
  await popup.locator("#reloadHint").waitFor({ state: "hidden" });
  await popup.locator("#siteRow").click();
  await popup.locator("#addCurrent").click();
  assert.equal(await popup.locator("#domain").inputValue(), "work.example");
  const initial = await checkHeight(popup);
  assert.ok(initial < 596);
  await capture(popup, "chrome-empty-rules");
  await popup.locator("#target").selectOption("1");
  await popup.locator("#domain").press("Enter");
  await popup.locator("#rules .route").first().waitFor();
  await popup.locator("#rules .route").first().click();
  await popup.waitForFunction(() => document.querySelector("#rules .route").textContent === "Напрямую");
  await popup.locator("#fillSite").click();
  await popup.locator("#insert").click();
  await popup.locator("#ruleEditor .alert").waitFor({ state: "visible" });
  assert.equal(await popup.locator("#rules .route").count(), 1);
  await popup.locator("#domain").fill("a".repeat(62) + ".long.example");
  await popup.locator("#insert").click();
  await popup.waitForFunction(() => document.querySelectorAll("#rules .route").length === 2);
  await checkWidth(popup);
  assert.ok((await checkHeight(popup)) > initial);
  await popup.locator("#rules").scrollIntoViewIfNeeded();
  await capture(popup, "chrome-rules");
  await popup.setViewportSize({ width: 320, height: 300 });
  assert.ok((await checkHeight(popup)) > 300);
  const footer = await popup.locator("#ruleEditor .buttons").boundingBox();
  assert.ok(footer.y + footer.height <= 301);
  await popup.setViewportSize({ width: 320, height: 596 });
  await checkWidth(popup);
  await popup.locator("#rules .square").first().click();
  await popup.waitForFunction(() => document.querySelectorAll("#rules .route").length === 1);
  assert.equal(await popup.locator("#count").innerText(), "0");
  await popup.locator("#saveRules").click();
  await popup.locator("#ruleEditor").waitFor({ state: "hidden" });
  assert.equal(await popup.locator("#count").innerText(), "1");
  await popup.locator("#routing").click();
  await popup.locator("#rules .square").click();
  await popup.locator("#ruleEditor .buttons [data-close]").click();
  await popup.locator("#ruleEditor").waitFor({ state: "hidden" });
  assert.equal(await popup.locator("#count").innerText(), "1");
}

/**
 * Проверить команды работающего прокси и возврат к управлению через Desktop.
 * @param {Object} popup Изолированная страница расширения.
 * @param {Function} capture Сохранение снимков переключателей и состояния.
 * @returns {Promise<void>} Подтверждение скрытия реквизитов и корректной смены режима.
 */
async function checkSolo(popup, capture) {
  await popup.locator("#options").click();
  await popup.locator("#rtc").selectOption("block");
  await checkWidth(popup);
  await popup.locator("#rtc").scrollIntoViewIfNeeded();
  await checkHeight(popup);
  await capture(popup, "chrome-options");
  await popup.locator("#saveOptions").click();
  await popup.locator("#optionsEditor").waitFor({ state: "hidden" });
  assert.match(await popup.locator("#regionSummary").innerText(), /блокировка/);
  await popup.locator("#options").click();
  await popup.locator("#rtc").selectOption("off");
  await popup.keyboard.press("Escape");
  await popup.locator("#optionsEditor").waitFor({ state: "hidden" });
  assert.match(await popup.locator("#regionSummary").innerText(), /блокировка/);
  await popup.setViewportSize({ width: 384, height: 596 });
  await popup.locator("#toggle").click();
  await popup.waitForFunction(() => document.getElementById("toggle").dataset.active === "true");
  assert.equal(await popup.locator("#edit").isDisabled(), true);
  assert.equal(await popup.locator("#site").innerText(), "work.example");
  assert.doesNotMatch(await popup.locator("body").innerText(), /private|fixture-password|fixture-user/);
  await popup.waitForFunction(() => document.getElementById("title").textContent === "Напрямую");
  assert.match(await popup.locator("#detail").innerText(), /work\.example/);
  await capture(popup, "chrome-solo");
  await popup.locator("#routing").click();
  assert.ok(await popup.locator("#defaultRoute").isDisabled());
  assert.ok(await popup.locator("#rules .route").isDisabled());
  assert.equal(await popup.locator("#insert").isVisible(), false);
  await popup.keyboard.press("Escape");
  await popup.locator("#desktop").click();
  await popup.locator("#confirmMode").waitFor({ state: "visible" });
  assert.ok((await checkHeight(popup)) < 400);
  await popup.keyboard.press("Escape");
  assert.equal(await popup.locator("#toggle").getAttribute("data-active"), "true");
  await popup.locator("#toggle").click();
  await popup.locator("#edit").click();
  await popup.locator("#remove").click();
  assert.equal(await popup.locator("#remove").innerText(), "Точно?");
  await popup.locator("#cancel").click();
  await popup.locator("#desktop").click();
  await popup.locator("#standalone").waitFor({ state: "hidden" });
  await popup.locator("#retry").waitFor({ state: "visible" });
}

/**
 * Удержать ответ о вкладке и отдельно задержать запись выбора сервером расширения.
 * @param {Object} popup Изолированная локальная страница.
 * @returns {Promise<void>} Подтверждение состояния элементов перед переключением и запуском.
 */
async function checkDelayedSelection(popup) {
  await popup.evaluate(() => {
    const send = chrome.runtime.sendMessage;
    const status = Promise.withResolvers();
    const save = Promise.withResolvers();
    window.delay = { status, save };
    chrome.runtime.sendMessage = async (message) => {
      if (message.type !== "solo") {
        await status.promise;
        return send(message);
      }
      if (message.command === "choose") await save.promise;
      if (message.command === "start") window.startedWith = message.expected;
      return send(message);
    };
  });
  await popup.locator("#solo").click();
  const select = popup.locator("#profiles");
  await select.selectOption("1");
  assert.equal(await popup.locator("#toggle").isDisabled(), true);
  assert.equal(await select.isDisabled(), true);
  await popup.evaluate(() => window.delay.save.resolve());
  await popup.waitForFunction(() => document.getElementById("server").textContent.includes("second.example"));
  await popup.locator("#routing").click();
  await popup.locator("#defaultRoute").selectOption("0");
  await popup.locator("#saveRules").click();
  await popup.locator("#ruleEditor").waitFor({ state: "hidden" });
  await popup.locator("#toggle").click();
  const expected = await popup.evaluate(() => {
    window.delay.status.resolve();
    return window.startedWith;
  });
  assert.equal(expected.profile.host, "second.example");
  assert.equal(expected.defaultProxy, false);
  assert.deepEqual(Object.keys(expected.profile).sort(), ["host", "name", "port", "scheme"]);
}

/**
 * Открыть локальные HTML, CSS и JavaScript редактора без подключения к реальным серверам.
 * @param {Object} context Тестовый профиль Chromium.
 * @param {string} extension Путь к тестовой копии расширения.
 * @param {Function} capture Необязательная запись кадров.
 * @returns {Promise<void>} Успешная проверка состояния формы и отсутствия ошибок страницы.
 */
async function verifyEditor(context, extension, capture) {
  const popup = await context.newPage();
  const errors = [];
  popup.on("pageerror", (error) => errors.push(String(error)));
  try {
    await popup.setViewportSize({ width: 384, height: 596 });
    await popup.addInitScript(installFixture);
    await popup.goto(pathToFileURL(path.join(extension, "popup.html")).href);
    await popup.locator("#retry").waitFor({ state: "visible" });
    assert.ok((await checkHeight(popup)) < 596);
    await capture(popup, "chrome-home");
    await checkEditor(popup, capture);
    await checkRules(popup, capture);
    await checkSolo(popup, capture);
    await checkDelayedSelection(popup);
    assert.deepEqual(errors, []);
  } finally {
    await popup.close();
  }
}

module.exports = { verifyEditor };
