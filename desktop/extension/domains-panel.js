// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

/** @file Проверка доменов открытой страницы и явный переход к черновику правила. */
"use strict";

globalThis.domainPanelUI = (() => {
  const panel = byId("domainPanel");
  const content = byId("domainRows");
  const note = byId("domainNote");
  const source = byId("domainSource");
  const apply = byId("domainApply");
  const back = byId("domainBack");
  const error = panel.querySelector(".alert");
  let generation = 0;

  /** Уничтожить ссылки на имена и элементы предыдущего документа. */
  function clear() {
    generation++;
    content.replaceChildren();
    source.textContent = note.textContent = "";
    apply.onclick = back.onclick = null;
    apply.hidden = true;
    error.hidden = true;
  }

  /** Скрыть действие для служебных страниц и адресов без домена. */
  function reset(state) {
    if (panel.open) panel.close();
    clear();
    const available = Boolean(state.site && desktopRoutes.hostname(state.site, true));
    byId("domainCard").hidden = !available;
    byId("siteDomains").hidden = !available || !byId("projection").hidden;
    byId("domainSummary").textContent = mode.solo ? "Сравнить правила сайтов" : "Сверить с каталогом Desktop";
  }

  /** Сравнить правила одного режима на одном снимке. */
  async function read(action, extra = {}) {
    const site = profile.site;
    const tabId = await currentTab();
    const data = await chrome.runtime.sendMessage({
      type: "tabDomains", action, site, tabId, solo: mode.solo, ...extra,
    });
    if (data?.result === "ok" && mode.solo) {
      const primary = desktopRoutes.soloRoute(mode.policy, site).proxy;
      for (const row of data.rows) {
        const { proxy } = desktopRoutes.soloRoute(mode.policy, row.host);
        row.same = proxy === primary;
        row.label = proxy ? "Через прокси" : "Напрямую";
      }
    }
    return data;
  }

  /** По кнопке проверки региона показываем только сводку без передачи имён в Desktop. */
  async function summary(version) {
    if (byId("domainCard").hidden) return;
    try {
      const data = await read("summary");
      if (version === revision && data?.result === "ok") {
        const others = data.rows.filter((row) => row.same === false).length;
        const total = "Доменов · " + data.rows.length + (data.limited ? "+" : "");
        byId("domainSummary").textContent = total + (others ? " · Через другой выход — " + others : "");
      }
    } catch {
      // Недоступный список не мешает проверке региона.
    }
  }

  /** Все подписи из страницы и каталога вставляются только как текст. */
  function element(tag, parent, text, className = "") {
    const node = document.createElement(tag);
    node.className = className;
    if (text) node.textContent = text;
    parent.append(node);
    return node;
  }

  /** Отдельный список для каждого результата сравнения, внутри него строки сервисов. */
  function list(data, origin) {
    byId("domainTitle").textContent = "Домены вкладки";
    source.textContent = data.rows[0].host + " · " + (data.rows[0].label || "Нет прогноза маршрута");
    content.replaceChildren();
    apply.hidden = error.hidden = true;
    for (const [same, title] of [
      [false, "Другой маршрут по правилам"],
      [true, "Как у основного сайта"],
      [undefined, "Нет данных для сравнения"],
    ]) {
      const groups = new Map();
      for (const row of data.rows) {
        if (row.same !== same) continue;
        const key = row.service?.id || row.host;
        if (!groups.has(key)) groups.set(key, []);
        groups.get(key).push(row);
      }
      if (!groups.size) continue;
      element("strong", content, title, same === false ? "different" : "");
      const card = element("div", content, "", "card");
      for (const rows of groups.values()) {
        const { service, host } = rows[0];
        const line = element("button", card, "", "line");
        const copy = element("span", line, "", "copy");
        element("strong", copy, service ? service.name + " · " + rows.length : host);
        const routes = [...new Set(rows.map((row) => row.label).filter(Boolean))];
        if (routes.length) element("small", copy, routes.length > 1 ? "Разные маршруты" : routes[0]);
        if (service) element("small", copy, host + (rows.length > 1 ? " и ещё " + (rows.length - 1) : ""));
        element("span", line, "›", "domainArrow").setAttribute("aria-hidden", "true");
        line.onclick = () => detail(data, rows, origin);
      }
    }
    note.textContent = "По правилам, без проверки соединений. Список ресурсов страницы и фреймов может быть неполным." +
      (data.limited ? " Показаны первые 64 домена." : "") +
      (mode.solo || data.catalog ? "" : data.busy ? " Desktop занят. Повторите проверку." :
        " Чтобы выбрать сервис или изменить правила, откройте совместимый Desktop.");
    back.onclick = () => {
      panel.close();
      openPanel(origin);
    };
  }

  /** Выбирать полный набор можно только отдельно от конкретных имён. */
  function detail(data, rows, origin) {
    const service = rows[0].service;
    byId("domainTitle").textContent = service?.name || "Домен";
    source.textContent = "Основной сайт · " + data.rows[0].host;
    content.replaceChildren();
    error.hidden = true;
    back.onclick = () => list(data, origin);
    const card = element("div", content, "", "card");
    const boxes = rows.map((row) => {
      const label = element("label", card, "", "check");
      const copy = element("span", label, "", "copy");
      element("strong", copy, row.host);
      element("small", copy, row.label || "Нет прогноза маршрута");
      const box = element("input", label);
      box.type = "checkbox";
      box.checked = rows.length === 1;
      box.value = row.host;
      return box;
    });
    let whole;
    if (service) {
      const label = element("label", content, "", "card check");
      const copy = element("span", label, "", "copy");
      element("strong", copy, "Весь сервис · " + service.name);
      element("small", copy, "Условий · " + service.count + ". Включая другие адреса" +
        (service.apps ? " и приложения." : "."));
      whole = element("input", label);
      whole.type = "checkbox";
    }
    const selected = () => boxes.filter((box) => box.checked).map((box) => box.value);
    const update = () => {
      for (const box of boxes) box.disabled = Boolean(whole?.checked);
      apply.disabled = !whole?.checked && !selected().length;
    };
    for (const box of boxes) box.onchange = update;
    if (whole) whole.onchange = update;
    update();
    note.textContent = mode.solo
      ? mode.enabled ? "Чтобы изменить правила сайтов, отключите прокси." :
        "В черновике выбранные домены и поддомены получат маршрут основного сайта во всех вкладках."
      : data.catalog ? "Правило затронет все сайты и программы. Без подтверждения в Desktop ничего не изменится." :
        "Для изменения правил откройте совместимый Desktop и повторите проверку.";
    apply.hidden = mode.solo ? mode.enabled : !data.catalog;
    apply.textContent = mode.solo ? "Открыть черновик" : "Проверить в Desktop";
    apply.onclick = () => preview(data, whole?.checked ? [rows[0].host] : selected(),
      whole?.checked ? service.id : undefined);
    panel.querySelector(".page").scrollTop = 0;
  }

  /** Перепроверить документ перед передачей выбранных имён в редактор. */
  async function preview(data, selected, service) {
    const id = generation;
    apply.disabled = back.disabled = true;
    error.hidden = true;
    try {
      const response = await read("preview", { selected, service, documentId: data.documentId });
      if (id !== generation) return;
      if (response?.result === "opened") {
        note.textContent = "Откройте Desktop, выберите группу и проверьте изменения.";
        apply.hidden = true;
      } else if (response?.result === "draft" && mode.solo) {
        const message = globalThis.draftTabDomains(selected);
        if (!message) return panel.close();
        showError(message);
      } else if (response?.result === "busy") {
        showError("Завершите редактирование в Desktop и повторите.");
      } else {
        showError("Не удалось открыть черновик. Проверьте вкладку заново.");
      }
    } catch {
      if (id === generation) showError("Не удалось передать выбранные домены.");
    } finally {
      if (id === generation) apply.disabled = back.disabled = false;
    }
  }

  /** Запросить актуальный список единожды при переходе из проверки. */
  async function open(origin) {
    byId(origin).close();
    clear();
    const id = generation;
    byId("domainTitle").textContent = "Домены вкладки";
    back.disabled = false;
    back.onclick = () => { panel.close(); openPanel(origin); };
    source.textContent = "Проверяем доступные домены…";
    openPanel("domainPanel");
    try {
      const data = await read("lookup");
      if (id !== generation) return;
      if (data?.result !== "ok") throw Error();
      list(data, origin);
    } catch {
      if (id === generation) source.textContent = "Не удалось прочитать страницу. Проверьте вкладку и разрешения.";
    }
  }

  panel.addEventListener("close", () => { if (!panel.open) clear(); });
  byId("tabDomains").onclick = () => open("tabPanel");
  byId("siteDomains").onclick = () => open("sitePanel");
  if (profile) reset(profile);
  return { reset, summary };
})();
