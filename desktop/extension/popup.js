// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

/** @file Отображение состояния и проверка региона открытой страницы. */
"use strict";

/**
 * Найти элемент окна по идентификатору.
 * @param {string} id Идентификатор элемента.
 * @returns {HTMLElement} Элемент окна.
 */
const byId = (id) => document.getElementById(id);

/** Заголовок и пояснение для каждого состояния фоновой службы. */
const messages = {
  standby: ["Прокси для Chrome", "Только сайты в этом профиле браузера."],
  proxy: ["Прокси включён", "Работает по правилам сайтов. Регион браузера сохранён."],
  badLogin: [
    "Ошибка входа",
    "Прокси повторно запросил авторизацию. Отключите прокси и проверьте логин и пароль.",
  ],
  direct: ["Прямое подключение", "Для Chrome в Desktop выбран прямой маршрут."],
  bypass: ["Напрямую", "Сайт использует настройки браузера."],
  blocked: ["Маршрут остановлен", "Проверьте серверы и лимит в Desktop."],
  internal: ["Откройте сайт", "Для просмотра маршрута нужна обычная вкладка HTTP или HTTPS."],
  starting: ["Проверяем связь…", "Ожидаем ответ клиента."],
  unlinked: [
    "Включите связь",
    "В Desktop откройте «Регион Chrome» и включите связь. Затем нажмите «Повторить».",
  ],
  desktop_off: ["Desktop не запущен", "Откройте приложение на компьютере. Сейчас действует регион браузера."],
  offline: [
    "Туннель отключён",
    "Подключитесь в Desktop. Регион будет определён отдельно для каждого выхода.",
  ],
  pending: ["Определяем регион…", "Ждём подтверждения внешнего IP и часового пояса."],
  unavailable: [
    "Регион недоступен",
    "Проверьте связь и совместимость версий с Desktop. Сайты используют регион браузера.",
  ],
  mismatch: [
    "Регион не совпал",
    "IP или страна изменились во время проверки. Проверьте ротацию IP на прокси.",
  ],
  ready: ["Регион включён", "Обновите открытые вкладки. Координаты определены по IP и могут быть неточными."],
  ruleLimit: [
    "Превышен лимит Chrome",
    "Регион браузера сохранён. Выберите более узкие наборы в Desktop и переподключитесь.",
  ],
  error: ["Ошибка расширения", "Разрешите расширению доступ к сайтам в Chrome и обновите вкладки."],
};
/** Последний отрисованный ответ для пропуска повторных уведомлений. */
let last;

/** Текущий ожидаемый регион активной вкладки. */
let profile;

/** Номер представления для отбрасывания устаревших результатов сравнения. */
let revision = 0;

/** Порядковый номер последнего запроса фоновой службе. */
let requestId = 0;

/**
 * Найти флаг в сетке 26 × 26. Первая буква задаёт строку, вторая — столбец.
 * @param {string} code Двухбуквенный код подтверждённого региона.
 * @returns {string} Положение фона от 0% до 100% с шагом в одну ячейку.
 */
function flagPosition(code) {
  const step = 100 / 25;
  return `${(code.charCodeAt(1) - 65) * step}% ${(code.charCodeAt(0) - 65) * step}%`;
}

/** Состояние самостоятельного режима без адреса сервера и данных авторизации. */
let mode = { solo: false, enabled: false, name: "" };

/**
 * Синхронизировать подпись источника с панелью профилей.
 * @param {Object} state Ответ службы управления режимом без данных входа.
 */
function updateMode(state) {
  const solo = state.mode === "solo";
  ++revision;
  ++requestId;
  last = undefined;
  mode = {
    solo,
    enabled: solo && state.enabled,
    name: solo ? (state.profiles[state.active]?.name ?? "") : "",
    defaultProxy: solo && state.rules.defaultProxy,
    domains: new Map(
      solo ? state.rules.items.filter((rule) => rule.kind === "domain").map((rule) => [rule.name, rule]) : [],
    ),
  };
}

/**
 * Обозначить состояние без подмены прогноза проверкой реальной передачи.
 * @param {string} status Код результата проверки.
 * @returns {string} Класс для цвета, индикатора и подсветки.
 */
function statusClass(status) {
  if (["error", "ruleLimit", "mismatch", "unavailable", "badLogin", "blocked"].includes(status))
    return "warning";
  if (["starting", "pending"].includes(status)) return "pending";
  if (["desktop_off", "unlinked", "offline", "standby", "internal"].includes(status)) return "idle";
  return "ready";
}

/**
 * Сформировать подпись фактического источника параметров.
 * @param {string} status Состояние фонового процесса.
 * @returns {string} Краткая подпись над направлением.
 */
function sourceLabel(status) {
  if (mode.solo) return mode.enabled ? "Прокси включён" : "Прокси отключён";
  if (status === "starting") return "Проверка связи";
  if (status === "desktop_off" || status === "unlinked") return "Нет связи с Desktop";
  if (status === "error") return "Chrome";
  return "Desktop на связи";
}

/**
 * Показать безопасное русское название страны только при наличии кода.
 * @param {string} code Двухбуквенный код страны.
 * @returns {string} Название либо пустая строка без подтверждённых данных.
 */
function countryName(code) {
  if (!/^[A-Z]{2}$/.test(code ?? "")) return "";
  return new Intl.DisplayNames(["ru"], { type: "region" }).of(code) ?? "";
}

/**
 * Вывести состояние текущего сайта и ожидаемое направление.
 * @param {Object} state Ответ фонового обработчика.
 */
function showDestination(state) {
  const { status, site, expected, reason } = state;
  const [title, detail] = messages[status] || messages.error;
  const code = status === "ready" ? state.country : state.exitCountry;
  const country = countryName(code);
  document.body.className = statusClass(status);
  byId("source").textContent = sourceLabel(status);
  byId("siteRow").hidden = !site;
  byId("site").textContent = site || "";
  byId("route").hidden = !expected;
  byId("expected").textContent = expected || "";
  byId("reason").textContent = reason || "";
  byId("flag").hidden = !country;
  byId("flag").style.backgroundPosition = country ? flagPosition(code) : "";
  byId("title").textContent = country || title;
  byId("detail").textContent = country ? title + ". " + detail : detail;
  if (mode.solo && mode.enabled && site && status === "proxy") {
    // Без геопривязки служба сообщает только об активном PAC. Выбор сайта остаётся прогнозом.
    const rule = desktopRoutes.matched(mode.domains, site.toLowerCase().replace(/\.$/, ""));
    const viaProxy = rule?.proxy ?? mode.defaultProxy;
    byId("title").textContent = viaProxy ? mode.name : "Напрямую";
    byId("detail").textContent = rule ? "По правилу для " + rule.name : "По умолчанию для сайтов";
  } else if (status === "ready") {
    const source = expected ? "Прогноз по правилам Desktop" : "Регион из Desktop";
    byId("detail").textContent = mode.solo ? mode.name || "Регион прокси" : source;
  }
}

/**
 * Отделить страну сетевого выхода от параметров, доступных странице.
 * @param {Object} state Состояние текущей вкладки.
 */
function showRegion(state) {
  const { status, country, locale, zone } = state;
  const ready = status === "ready";
  const direct = status === "direct" || status === "bypass";
  const visible = ready || direct || Boolean(state.expected);
  byId("projection").hidden = !visible;
  byId("regionRow").hidden = !visible;
  byId("region").hidden = !ready;
  byId("regionLabel").hidden = ready;
  byId("regionLabel").textContent = status === "blocked" ? "Не применяется" : "Настройки браузера";
  byId("country").textContent = ready ? countryName(country) : "";
  byId("language").textContent = ready ? locale : "";
  byId("zone").textContent = ready ? zone : "";
  byId("actions").hidden = !ready;
  byId("retry").hidden = status !== "unlinked";
}

/**
 * Сбросить устаревшие данные после изменения сайта, режима или состояния маршрута.
 * @param {Object} state Ответ фонового обработчика.
 */
function display(state) {
  const key = JSON.stringify([state, mode]);
  if (last === key) return;
  last = key;
  profile = state;
  ++revision;
  byId("result").hidden = true;
  byId("result").textContent = "";
  showDestination(state);
  showRegion(state);
}

/**
 * Запросить состояние для активной вкладки.
 * @param {string} [type] Команда проверки или переподключения.
 * @returns {Promise<void>} Завершение обновления.
 */
async function check(type = "status") {
  const request = ++requestId;
  try {
    const [tab] = await chrome.tabs.query({ active: true, currentWindow: true });
    const url = /^https?:\/\//i.test(tab?.url || "") ? new URL(tab.url).origin : undefined;
    const response = await chrome.runtime.sendMessage({ type, url });
    if (request === requestId) display({ ...response, site: url ? new URL(url).hostname : undefined });
  } catch {
    if (request === requestId) display({ status: "error" });
  }
}

/**
 * Сформировать пояснение о совпадении языка и часового пояса.
 * @param {boolean[]} matches Результаты проверки языка и пояса.
 * @returns {string} Сообщение для пользователя.
 */
function comparisonText([language, timeZone]) {
  if (language && timeZone) return "Язык и часовой пояс страницы совпадают с выбранным регионом.";
  const difference = language
    ? "Часовой пояс отличается."
    : timeZone
      ? "Язык отличается."
      : "Язык и часовой пояс отличаются.";
  return difference + " Обновите вкладку и проверьте снова.";
}

/**
 * Вернуть только два признака совпадения, не извлекая другие данные страницы.
 * @param {number} tabId Вкладка, для которой пользователь запросил проверку.
 * @param {Object} expected Ожидаемые язык и часовой пояс на момент запуска.
 * @returns {Promise<boolean[]>} Совпадение языка и времени в указанном порядке.
 */
async function compareRegion(tabId, expected) {
  const [{ result: matches }] = await chrome.scripting.executeScript({
    target: { tabId },
    world: "MAIN",
    args: [expected.locale, expected.zone],
    func: (locale, zone) => {
      const canonical = new Intl.DateTimeFormat("en", { timeZone: zone }).resolvedOptions().timeZone;
      return [
        navigator.language === locale,
        new Intl.DateTimeFormat().resolvedOptions().timeZone === canonical,
      ];
    },
  });
  if (
    !Array.isArray(matches) ||
    matches.length !== 2 ||
    !matches.every((value) => typeof value === "boolean")
  )
    throw Error("Invalid region comparison");
  return matches;
}

/**
 * Сравнить регион активного документа с ожидаемым.
 * @returns {Promise<void>} Завершение проверки страницы.
 */
async function inspectTab() {
  if (profile?.status !== "ready") return;
  const version = ++revision;
  const result = byId("result");
  result.hidden = true;
  let ok = false;
  let text;
  try {
    const [tab] = await chrome.tabs.query({ active: true, currentWindow: true });
    if (version !== revision) return;
    if (tab?.incognito || !/^https?:\/\//.test(tab?.url || "")) throw new Error("Restricted tab");
    if (new URL(tab.url).hostname !== profile.site) {
      await check();
      return;
    }
    const matches = await compareRegion(tab.id, profile);
    ok = matches[0] && matches[1];
    text = comparisonText(matches);
  } catch {
    text = "Нет доступа к странице. Откройте HTTP- или HTTPS-сайт и проверьте разрешения расширения.";
  }
  if (version !== revision) return;
  result.textContent = text;
  result.dataset.ok = String(ok);
  result.hidden = false;
}

byId("check").addEventListener("click", inspectTab);
byId("retry").addEventListener("click", () => check("retry"));
byId("refresh").addEventListener("click", async () => {
  try {
    await chrome.tabs.reload();
    window.close();
  } catch {
    byId("detail").textContent = "Обновите страницу вручную.";
  }
});
check();
setInterval(check, 1000);
