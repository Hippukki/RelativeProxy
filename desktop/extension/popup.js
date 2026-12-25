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
const messages = {
  standby: ["Отключено", "Выберите профиль для подключения."],
  proxy: ["Прокси включён", "Трафик Chrome идёт по заданным правилам. Регион браузера сохранён."],
  badLogin: [
    "Ошибка входа",
    "Прокси повторно запросил авторизацию. Отключите прокси и проверьте логин и пароль.",
  ],
  direct: ["Прямое подключение", "Для Chrome в Desktop выбран прямой маршрут."],
  bypass: [
    "Прямой маршрут сайта",
    "Сайт использует регион браузера. После изменения маршрута обновите вкладку.",
  ],
  blocked: [
    "Маршрут остановлен",
    "Проверьте доступность серверов и лимит в Desktop. Для этого сайта другой выход не выбран.",
  ],
  internal: ["Откройте сайт", "Для просмотра маршрута нужна обычная вкладка HTTP или HTTPS."],
  starting: ["Проверяем связь…", "Ожидаем ответ клиента."],
  unlinked: [
    "Нужна связь с Desktop",
    "В Desktop откройте «Регион Chrome» и включите связь. Затем нажмите «Повторить».",
  ],
  desktop_off: ["Ожидаем Desktop", "Запустите Relative Proxy Desktop. Пока действует регион браузера."],
  offline: [
    "Туннель отключён",
    "Подключитесь в Desktop. Регион будет определён отдельно для каждого выхода.",
  ],
  pending: ["Определяем регион…", "Ждём подтверждения внешнего IP и часового пояса."],
  unavailable: ["Регион недоступен", "До следующей проверки сайты используют регион браузера."],
  mismatch: [
    "Регион не совпал",
    "IP или страна изменились во время проверки. Проверьте ротацию IP на прокси.",
  ],
  ready: ["Регион включён", "Обновите открытые вкладки. Координаты определены по IP и могут быть неточными."],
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

/**
 * Выбрать оформление готового, проблемного или промежуточного состояния.
 * @param {string} status Код состояния фоновой службы.
 * @returns {string} Класс окна или пустая строка для нейтрального оформления.
 */
function statusClass(status) {
  if (status === "ready" || status === "proxy") return "ready";
  if (["error", "mismatch", "unavailable", "badLogin", "blocked"].includes(status)) return "warning";
  return "";
}

/**
 * Обновить состояние и сбросить устаревший результат проверки.
 * @param {Object} state Ответ фонового обработчика.
 */
function display(state) {
  const key = JSON.stringify(state);
  if (last === key) return;
  last = key;
  profile = state;
  ++revision;
  byId("result").hidden = true;
  const { status, country, locale, zone } = state;
  const ready = status === "ready";
  const [title, detail] = messages[status] || messages.error;
  document.body.className = statusClass(status);
  byId("site").hidden = !state.site;
  byId("site").textContent = state.site || "";
  byId("route").hidden = !state.expected;
  byId("expected").textContent = state.expected || "";
  byId("reason").textContent = state.reason || "";
  byId("exitCountry").hidden = !state.exitCountry;
  byId("exitCountry").textContent = state.exitCountry
    ? "Страна выхода · " + new Intl.DisplayNames(["ru"], { type: "region" }).of(state.exitCountry)
    : "";
  byId("title").textContent = title;
  byId("detail").textContent = detail;
  byId("region").hidden = !ready;
  byId("country").textContent = ready ? new Intl.DisplayNames(["ru"], { type: "region" }).of(country) : "";
  byId("flag").style.backgroundPosition = ready ? flagPosition(country) : "";
  byId("language").textContent = ready ? locale : "";
  byId("zone").textContent = ready ? zone : "";
  byId("retry").hidden = status !== "unlinked";
  byId("actions").hidden = !ready;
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
 * Сравнить регион активного документа с ожидаемым.
 * @returns {Promise<void>} Завершение проверки страницы.
 */
async function inspectTab() {
  if (profile?.status !== "ready") return;
  const version = ++revision;
  const result = byId("result");
  result.hidden = true;
  let ok = false,
    text;
  try {
    const [tab] = await chrome.tabs.query({ active: true, currentWindow: true });
    if (tab?.incognito || !/^https?:\/\//.test(tab?.url || "")) throw new Error("Restricted tab");
    const [{ result: matches }] = await chrome.scripting.executeScript({
      target: { tabId: tab.id },
      world: "MAIN",
      args: [profile.locale, profile.zone],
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
      throw Error();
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
