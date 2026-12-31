// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

/** @file Одноразовая проверка доступных ресурсов вкладки. Нет фоновой записи истории. */
"use strict";

const tabDomains = (() => {
  const maximum = 64;

  /**
   * Выполняется в изолированном мире каждого доступного документа.
   * Полные адреса не выходят из фрейма.
   * @param {number} limit Число имён в одном результате.
   * @returns {Object} Собственный хост и домены загруженных ресурсов.
   */
  function readFrame(limit) {
    const hosts = new Set();
    for (const entry of performance.getEntriesByType("resource")) {
      try {
        const url = new URL(entry.name);
        if (!["http:", "https:"].includes(url.protocol)) continue;
        const name = url.hostname.replace(/\.$/, "");
        if (name.length <= 253 && name.includes(".") && !/^[0-9.]+$/.test(name)) hosts.add(name);
        if (hosts.size > limit) break;
      } catch {
        // Записи без корректного URL не участвуют в проверке.
      }
    }
    const site = /^https?:$/.test(location.protocol) ? location.hostname.replace(/\.$/, "") : "";
    return { site, hosts: [...hosts] };
  }

  /**
   * Подтвердить активный документ, не принимая имена для каталога из скриптов страницы.
   * @param {Object} message Параметры открытой панели расширения.
   * @returns {Promise<Object>} Снимок имён с идентификатором документа.
   */
  async function snapshot({ tabId, site, documentId }) {
    const [tab] = await chrome.tabs.query({ active: true, currentWindow: true });
    if (!eligible(tab) || !tab.url || tab.id !== tabId || !site ||
        desktopRoutes.hostname(new URL(tab.url).hostname, true) !== site) return null;
    const frames = await chrome.scripting.executeScript({
      target: { tabId, allFrames: true }, world: "ISOLATED", func: readFrame, args: [maximum],
    });
    const main = frames.find((entry) => entry.frameId === 0);
    if (!main?.documentId || main.result?.site !== site || (documentId && documentId !== main.documentId))
      return null;

    // Хосты вложенных документов важнее длинного хвоста картинок и шрифтов.
    const hosts = new Set([site]);
    function include(host) {
      if (host && hosts.size <= maximum && desktopRoutes.hostname(host, true) === host) hosts.add(host);
    }
    for (const { result } of frames) include(result?.site);
    for (const { result } of frames) {
      for (const host of result?.hosts || []) include(host);
    }
    const [current] = await chrome.tabs.query({ active: true, currentWindow: true });
    if (!eligible(current) || current.id !== tabId || current.url !== tab.url) return null;
    return {
      hosts: [...hosts].slice(0, maximum),
      limited: hosts.size > maximum || frames.some(({ result }) => result?.hosts.length > maximum),
      documentId: main.documentId,
    };
  }

  /** Для старого моста нельзя сравнить два выхода одного типа из разных групп. */
  function sameExit(primary, route) {
    if (primary.kind === "pending" || route.kind === "pending") return undefined;
    if (primary.kind !== route.kind) return false;
    if (primary === route || primary.kind === "direct" || primary.kind === "blocked") return true;
    if (primary.exitIndex === undefined || route.exitIndex === undefined) return undefined;
    return primary.exitIndex === route.exitIndex;
  }

  /**
   * Отобразить именно правило Desktop. Два разных профиля могут иметь одинаковую страну.
   * @param {string[]} hosts Основной документ и остальные узлы.
   * @returns {Object[]} Прогнозы без координат и параметров подключений.
   */
  function describe(hosts) {
    const urls = hosts.map((name) => "https://" + name);
    const primary = browserPolicy && desktopRoutes.resolve(browserPolicy, urls[0]).route;
    return urls.map((url, index) => {
      const row = { host: hosts[index] };
      if (!primary) return row;
      const { route } = desktopRoutes.resolve(browserPolicy, url);
      row.same = sameExit(primary, route);
      row.label = desktopRoutes.describe(browserPolicy, url, status).expected;
      return row;
    });
  }

  /**
   * Для сводки достаточно локальных правил. Каталог запрашивается только при открытии списка.
   * @param {Object} message Команда из popup, уже проверенная по отправителю.
   * @returns {Promise<Object>} Сводка, домены или подтверждение перехода к черновику.
   */
  async function request(message) {
    const { action, site, selected, service, solo } = message;
    if (!["summary", "lookup", "preview"].includes(action) || solo !== Boolean(standalone))
      return { result: "changed" };
    const data = await snapshot(message);
    if (!data || solo !== Boolean(standalone)) return { result: "changed" };
    const { hosts, documentId, limited } = data;
    if (action === "preview") {
      if (!message.documentId || !Array.isArray(selected) || !selected.length || selected.length > maximum ||
          selected.some((host) => !hosts.includes(host)) || new Set(selected).size !== selected.length)
        return { result: "changed" };
      if (solo) return { result: "draft" };
      const query = { domains: "preview", site, hosts: selected };
      if (service !== undefined) {
        if (selected.length !== 1 || typeof service !== "string" || !/^[a-z0-9_-]{1,64}$/i.test(service))
          return { result: "changed" };
        query.service = service;
      }
      return openDesktop(site, query);
    }

    const lookup = !solo && action === "lookup" && canDomains
      ? await openDesktop(site, { domains: "lookup", site, hosts }) : null;
    if (solo !== Boolean(standalone)) return { result: "changed" };
    const rows = solo ? hosts.map((host) => ({ host })) : describe(hosts);
    const catalog = lookup?.result === "ok" && lookup.matches?.length === rows.length;
    if (catalog) rows.forEach((row, i) => { row.service = lookup.matches[i]; });
    return { result: "ok", documentId, rows, limited, catalog, busy: lookup?.result === "busy" };
  }

  return { request };
})();
