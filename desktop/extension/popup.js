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
    policy: solo ? desktopRoutes.soloPolicy(state) : null,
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
  byId("route").dataset.kind = state.kind || "";
  byId("openWindow").hidden = !state.canInspect || mode.solo;
  byId("flag").hidden = !country;
  byId("flag").style.backgroundPosition = country ? flagPosition(code) : "";
  byId("title").textContent = country || title;
  byId("detail").textContent = country ? title + ". " + detail : detail;
  if (mode.solo && mode.enabled && site && status === "proxy") {
    // Без геопривязки служба сообщает только об активном PAC. Выбор сайта остаётся прогнозом.
    const route = desktopRoutes.soloRoute(mode.policy, site);
    byId("title").textContent = route.proxy ? mode.name : "Напрямую";
    byId("detail").textContent = route.reason;
  } else if (status === "ready") {
    const source = expected ? "Прогноз по правилам Desktop" : "Регион из Desktop";
    byId("detail").textContent = mode.solo ? mode.name || "Регион прокси" : state.group || source;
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
  byId("projection").hidden = mode.solo || !visible;
  byId("regionRow").hidden = !visible;
  byId("region").hidden = !ready;
  byId("regionLabel").hidden = ready;
  byId("regionLabel").textContent = status === "blocked" ? "Не применяется" : "Настройки браузера";
  byId("country").textContent = ready ? countryName(country) : "";
  byId("language").textContent = ready ? locale : "";
  byId("zone").textContent = ready ? zone : "";
  byId("actions").hidden = !ready || !state.site;
  byId("retry").hidden = status !== "unlinked";
}

/**
 * Сбросить устаревшие данные после изменения сайта, режима или состояния маршрута.
 * @param {Object} state Ответ фонового обработчика.
 */
function display(state) {
  // Новый замер того же выхода не сбрасывает проверку языка открытой вкладки.
  const { latencyMs, ...route } = state;
  const key = JSON.stringify([route, mode]);
  if (last === key && profile?.latencyMs === latencyMs) return;
  profile = state;
  byId("latency").hidden = !latencyMs;
  byId("latency").textContent = latencyMs ? latencyMs + " мс" : "";
  byId("probeLabel").parentElement.hidden = !latencyMs;
  byId("probeLabel").textContent = byId("latency").textContent;
  if (last === key) return;
  last = key;
  ++revision;
  byId("result").hidden = true;
  byId("result").textContent = "";
  showDestination(state);
  showRegion(state);
  showSiteInfo(state);
  globalThis.groupAppearance?.update(state, mode);
  showTabInfo(state);
  if (!state.site && byId("sitePanel").open) byId("sitePanel").close();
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
    const url = !tab?.incognito && /^https?:\/\//i.test(tab?.url || "") ? new URL(tab.url) : null;
    const response = await chrome.runtime.sendMessage({ type, url: url?.origin });
    if (request !== requestId) return;
    // У распакованного расширения Chrome может открыть новую панель до перезагрузки старой службы.
    byId("reloadHint").hidden = !response?.status || response.supportsRuleDrafts === true;
    display({ ...response, site: url?.hostname.toLowerCase().replace(/\.$/, ""), tabId: tab?.id });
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
 * Открыть панель в самом popup. Нативный dialog ограничивает фокус и обрабатывает Escape.
 * @param {string} id Идентификатор панели.
 */
function openPanel(id) {
  const panel = byId(id);
  if (panel.open) return;
  byId("error").hidden = true;
  panel.showModal();
  panel.querySelector(".page").scrollTop = 0;
  panel.querySelector(".alert").hidden = true;
}

/**
 * Показать ошибку рядом с действующей формой.
 * @param {string} [message] Пустая строка снимает сообщение.
 */
function showError(message = "") {
  const area = document.querySelector("dialog[open] .alert") || byId("error");
  area.textContent = message;
  area.hidden = !message;
  if (message) area.scrollIntoView({ block: "nearest" });
}

/**
 * Объяснить выбор назначения, сохранив различие между прогнозом и ответом сайта.
 * @param {Object} state Публичное состояние текущей вкладки.
 */
function showSiteInfo(state) {
  const { site, expected, group, reason, kind, status } = state;
  byId("hostLabel").textContent = site || "";
  const domain = site && desktopRoutes.hostname(site, true);
  byId("addCurrent").hidden = !mode.solo || !domain;
  byId("inspectRoute").hidden = mode.solo || !domain || !state.canInspect;
  byId("shareNotice").hidden = byId("inspectRoute").hidden;
  byId("fillSite").hidden = !domain;
  byId("groupLabel").parentElement.hidden = mode.solo || !group;
  byId("groupLabel").textContent = group || "";
  if (mode.solo) {
    const { proxy, reason } = desktopRoutes.soloRoute(mode.policy, site || "");
    byId("kindLabel").textContent = proxy ? "Прокси · " + (mode.name || "Профиль не выбран") : "Напрямую";
    byId("ruleReason").textContent = reason;
    byId("siteNotice").textContent = mode.enabled
      ? "Прогноз по правилам Chrome. Обновите вкладку после смены режима."
      : "Прокси выключен. Это прогноз после подключения.";
    return;
  }
  const type = {
    proxy: "Прокси",
    vpn: "VPN",
    direct: "Напрямую",
    pending: "Проверка",
    blocked: "Остановлено",
  }[kind];
  byId("kindLabel").textContent = type || expected || messages[status]?.[0] || "Нет данных";
  byId("ruleReason").textContent = reason || messages[status]?.[1] || "";
  byId("siteNotice").textContent = expected
    ? "Это прогноз по правилам Desktop. Фактический выход может отличаться при собственном DNS сайта или повторном использовании соединения."
    : "Подробные правила доступны при подключении Desktop с поддержкой маршрутов сайтов.";
}

/**
 * Очистить значения предыдущего документа и описать ожидаемый регион.
 * @param {Object} state Текущий прогноз.
 */
function showTabInfo(state) {
  globalThis.domainPanelUI?.reset(state);
  const ready = state.status === "ready" && Boolean(state.site);
  byId("tabPanelTitle").textContent = "Регион страницы";
  byId("checkedSite").textContent = state.site || "";
  byId("exitName").textContent = ready ? countryName(state.country) : byId("regionLabel").textContent;
  byId("localeExpected").textContent = ready ? state.locale : "—";
  byId("zoneExpected").textContent = ready ? state.zone : "—";
  for (const id of ["localeActual", "zoneActual"]) {
    byId(id).hidden = true;
    byId(id).textContent = "";
  }
  byId("checkAgain").hidden = !ready;
  byId("checkAgain").disabled = false;
  byId("reloadTab").hidden = !state.site;
  byId("tabNotice").textContent = ready
    ? "Проверка языка и часового пояса относится к основной странице. У вложенных страниц может быть другой маршрут."
    : messages[state.status]?.[1] || "Регион браузера сохранён.";
}

/**
 * Прочитать только два публичных значения по команде пользователя.
 * @param {number} tabId Вкладка для проверки.
 * @returns {Promise<string[]>} Язык и часовой пояс, проверенные в контексте расширения.
 */
async function readRegion(tabId) {
  const [{ result }] = await chrome.scripting.executeScript({
    target: { tabId },
    world: "MAIN",
    func: () => [navigator.language, new Intl.DateTimeFormat().resolvedOptions().timeZone],
  });
  if (
    !Array.isArray(result) ||
    result.length !== 2 ||
    !result.every((value) => typeof value === "string" && value.length <= 80)
  )
    throw Error("Invalid region data");
  return [
    Intl.getCanonicalLocales(result[0])[0],
    new Intl.DateTimeFormat("en", { timeZone: result[1] }).resolvedOptions().timeZone,
  ];
}

/**
 * Сверить текущую вкладку с той, для которой пользователь открыл панель.
 * @returns {Promise<number>} Идентификатор вкладки после проверки.
 */
async function currentTab() {
  const [tab] = await chrome.tabs.query({ active: true, currentWindow: true });
  if (
    tab?.incognito ||
    tab?.discarded ||
    !/^https?:\/\//i.test(tab?.url || "") ||
    tab.id !== profile?.tabId ||
    new URL(tab.url).hostname.replace(/\.$/, "") !== profile?.site
  )
    throw Error("Restricted or changed tab");
  return tab.id;
}

/**
 * Сравнить регион вкладки с ожидаемым, отбросить ответ прежнего документа или выхода.
 * @returns {Promise<void>} Завершение проверки.
 */
async function inspectTab() {
  if (profile?.status !== "ready") return;
  const version = ++revision;
  const expected = profile;
  const result = byId("result");
  showTabInfo(expected);
  openPanel("tabPanel");
  byId("tabPanelTitle").textContent = "Проверка вкладки";
  void globalThis.domainPanelUI?.summary(version);
  byId("checkAgain").disabled = true;
  result.textContent = "Проверяем вкладку…";
  result.dataset.ok = "";
  result.hidden = false;
  try {
    const tabId = await currentTab();
    if (version !== revision) return;
    const values = await readRegion(tabId);
    if (version !== revision) return;
    if ((await currentTab()) !== tabId || version !== revision) return;
    const canonical = new Intl.DateTimeFormat("en", { timeZone: expected.zone }).resolvedOptions().timeZone;
    const matches = [values[0] === Intl.getCanonicalLocales(expected.locale)[0], values[1] === canonical];
    for (const [index, id] of ["localeActual", "zoneActual"].entries()) {
      byId(id).textContent = "Во вкладке · " + values[index];
      byId(id).dataset.ok = String(matches[index]);
      byId(id).hidden = false;
    }
    byId("localeExpected").textContent = "Ожидается · " + expected.locale;
    byId("zoneExpected").textContent = "Ожидается · " + expected.zone;
    result.textContent = comparisonText(matches);
    result.dataset.ok = String(matches.every(Boolean));
  } catch {
    if (version !== revision) return;
    result.dataset.ok = "false";
    result.textContent =
      "Нет доступа к странице. Откройте HTTP- или HTTPS-сайт и проверьте разрешения расширения.";
  } finally {
    if (version === revision) byId("checkAgain").disabled = false;
  }
}

/**
 * Обновить только вкладку, выбранную при открытии панели.
 * @returns {Promise<void>} Завершение запроса к Chrome.
 */
async function reloadTab() {
  try {
    await chrome.tabs.reload(await currentTab());
    window.close();
  } catch {
    showError("Обновите страницу вручную.");
  }
}

/**
 * Только явная кнопка передаёт имя сайта через локальный мост. Окно можно открыть и без сайта.
 * @param {boolean} withSite Открыть проверку текущего домена.
 * @returns {Promise<void>} Подтверждение перехода или сообщение об ошибке.
 */
async function revealDesktop(withSite) {
  if (!profile?.canInspect || mode.solo) return;
  const site = withSite ? desktopRoutes.hostname(profile.site, true) : "";
  if (withSite && !site) return;
  const button = byId(withSite ? "inspectRoute" : "openWindow");
  button.disabled = true;
  try {
    const response = await chrome.runtime.sendMessage({ type: "inspect", site });
    if (response?.result === "opened") window.close();
    else if (response?.result === "busy") showError("Завершите открытую форму в Desktop и повторите.");
    else if (response?.result === "changed") showError("Вкладка изменилась. Проверьте сайт ещё раз.");
    else showError("Не удалось открыть Desktop. Проверьте связь и версию приложения.");
  } catch {
    showError("Desktop не ответил. Проверьте связь с приложением.");
  } finally {
    button.disabled = false;
  }
}

/**
 * Модальное окно не участвует в расчёте размера popup. Передаём Chrome высоту формы до
 * ограничения видимой областью, чтобы короткую панель можно было сменить более высокой.
 * Изменения текста, подсказок и списка правил также меняют нужную высоту.
 */
for (const panel of document.querySelectorAll("dialog")) {
  const page = panel.querySelector(".page");
  const header = panel.querySelector("header");
  const buttons = panel.querySelector(".buttons");
  const observer = new ResizeObserver(() => {
    if (!panel.open) return;
    const height = header.offsetHeight + page.scrollHeight + buttons.offsetHeight;
    document.body.style.setProperty("--panel-height", height + "px");
  });
  for (const element of [header, ...page.children, buttons]) observer.observe(element);
}

for (const button of document.querySelectorAll("[data-close]"))
  button.addEventListener("click", () => button.closest("dialog").close());
byId("help").addEventListener("click", () => {
  byId("version").textContent = chrome.runtime.getManifest().version;
  openPanel("about");
});
byId("siteRow").addEventListener("click", () => openPanel("sitePanel"));
byId("route").addEventListener("click", () => openPanel("sitePanel"));
byId("regionRow").addEventListener("click", () => openPanel("tabPanel"));
byId("check").addEventListener("click", inspectTab);
byId("checkAgain").addEventListener("click", inspectTab);
byId("refresh").addEventListener("click", reloadTab);
byId("reloadTab").addEventListener("click", reloadTab);
byId("openWindow").addEventListener("click", () => revealDesktop(false));
byId("inspectRoute").addEventListener("click", () => revealDesktop(true));
byId("retry").addEventListener("click", () => check("retry"));
check();
setInterval(check, 1000);
// Новая страница того же сайта может получить другие параметры до следующей проверки.
chrome.tabs.onUpdated?.addListener((id, change) => {
  if (id !== profile?.tabId || change.status !== "loading") return;
  last = undefined;
  ++revision;
  showTabInfo(profile);
  byId("result").hidden = true;
  byId("result").textContent = "";
  void check();
});
