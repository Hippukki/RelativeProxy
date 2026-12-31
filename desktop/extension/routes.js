// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

/** @file Проверка снимка Desktop и применение правил только к сайту соответствующего выхода. */
"use strict";

/** Число доменных правил самостоятельного режима и прежнего формата Desktop. */
const maxDomains = 128;

/**
 * Проверить метки имени сервера или сайта.
 * @param {string} name Имя в ASCII.
 * @param {boolean} site Проверять доменный суффикс сайта.
 * @returns {boolean} Признак допустимого имени.
 */
function validDnsName(name, site) {
  if (name.length > 253) return false;
  const labels = name.split(".");
  if (site && (labels.length < 2 || /^\d+$/.test(labels.at(-1)))) return false;
  return labels.every((label) => /^[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?$/.test(label));
}

const desktopRoutes = (() => {
  const maxRules = 8192;
  const maxParts = 192;
  const kinds = new Set(["direct", "blocked", "proxy", "vpn", "pending"]);
  let pending;
  let received;

  /**
   * Нормализовать адрес прокси или домен сайта.
   * @param {string} value Введённый адрес.
   * @param {boolean} [site=false] Применять правила для сайта.
   * @returns {string} Имя узла или пустая строка при ошибке.
   */
  function hostname(value, site = false) {
    try {
      let raw = value.trim().toLowerCase();
      if (site && /^https?:\/\//.test(raw)) {
        const url = new URL(raw);
        if (url.username || url.password) return "";
        raw = url.hostname;
      }
      if (site) raw = raw.replace(/^\*\./, "");
      raw = raw.replace(/\.$/, "");
      if (!raw || /[\\/@#?%\s]/.test(raw)) return "";
      if (raw.includes(":")) {
        if (site) return "";
        return ipv6Host(raw);
      }
      const result = new URL("http://" + raw).hostname;
      if (/^[0-9.]+$/.test(result) && (raw !== result || site || /^(0|127)\./.test(result))) return "";
      if (result === "localhost" || result.endsWith(".localhost")) return "";
      return validDnsName(result, site) ? result : "";
    } catch {
      return "";
    }
  }

  /**
   * Привести IPv6-адрес к записи без скобок.
   * @param {string} raw Подготовленная строка адреса.
   * @returns {string} Канонический адрес или пустая строка для исключённых адресов.
   */
  function ipv6Host(raw) {
    const literal = raw.startsWith("[") ? raw : "[" + raw + "]";
    if (!/^\[[a-f0-9:.]+\]$/.test(literal)) return "";
    const ip = new URL("http://" + literal).hostname.slice(1, -1);
    return ["::", "::1"].includes(ip) ? "" : ip;
  }

  /** Отозвать неполный пакет при смене соединения или ошибке протокола. */
  function clear() {
    pending = undefined;
    received = undefined;
  }

  /**
   * Проверить порядковые номера и UTF-8. До последней части действуют настройки браузера.
   * @param {Object} frame Сообщение от подтверждённого моста.
   * @returns {?Object} Полный снимок или null при подтверждении уже загруженной версии.
   */
  function assemble(frame) {
    if (frame.keep !== undefined) {
      if (frame.keep !== received || pending) throw Error("Unknown revision");
      return null;
    }
    if (frame.batch === undefined) {
      clear();
      return frame;
    }
    const { batch, index, count, data } = frame;
    if (
      frame.state !== "pending" ||
      typeof batch !== "string" ||
      !/^[a-f0-9]{32}$/.test(batch) ||
      !Number.isInteger(index) ||
      !Number.isInteger(count) ||
      count < 2 ||
      count > maxParts ||
      index < 0 ||
      index >= count ||
      typeof data !== "string" ||
      !data.length ||
      data.length > 40000
    )
      throw Error("Invalid chunk");

    if (index === 0) {
      // Для той же таблицы меняются только замеры. Новые правила применяем строго целиком.
      const refresh = received === batch;
      clear();
      pending = { batch, count, refresh, next: 0, bytes: new Uint8Array(count * 30000) };
    }
    if (pending?.batch !== batch || pending.count !== count || pending.next !== index)
      throw Error("Out of order");

    const bytes = atob(data);
    if (!bytes.length || (index !== count - 1 && bytes.length !== 30000)) throw Error("Truncated chunk");
    const start = index * 30000;
    for (let offset = 0; offset < bytes.length; offset++)
      pending.bytes[start + offset] = bytes.charCodeAt(offset);
    pending.next++;
    if (pending.next !== count) return pending.refresh ? null : { state: "pending" };

    const decoder = new TextDecoder("utf-8", { fatal: true });
    const packet = JSON.parse(decoder.decode(pending.bytes.subarray(0, start + bytes.length)));
    if (!packet?.browser) throw Error("Missing browser routes");
    received = batch;
    pending = undefined;
    return packet;
  }

  /**
   * Проверить текст, который будет показан как подпись, без интерпретации HTML и URL.
   * @param {string} value Подпись группы или сервиса.
   * @param {number} limit Максимальная длина.
   * @returns {boolean} Признак допустимой подписи.
   */
  function isLabel(value, limit) {
    return typeof value === "string" && value.length <= limit && !/[\p{Cc}\p{Cf}]/u.test(value);
  }

  /**
   * Разрешать регион только на проверенном выходе прокси или VPN.
   * @param {Object} entry Текущее назначение одной группы.
   * @returns {Object} Проверенное назначение.
   */
  function readRoute(entry) {
    const { kind, name, country, region, latencyMs } = entry;
    if (!kinds.has(kind) || !isLabel(name, 80) || !name.trim()) throw Error("Route");
    const remote = kind === "proxy" || kind === "vpn";
    if (!remote && (country !== undefined || region !== undefined)) throw Error("Unexpected region");
    if (
      latencyMs !== undefined &&
      (!remote || !Number.isInteger(latencyMs) || latencyMs < 1 || latencyMs > 60000)
    )
      throw Error("Invalid latency");
    if (country !== undefined && (typeof country !== "string" || !/^[A-Z]{2}$/.test(country)))
      throw Error("Country");
    if (region !== undefined && !["ready", "mismatch", "unavailable"].includes(region?.state))
      throw Error("Region state");

    const geo = region?.state === "ready" ? validateRegion(region, null) : null;
    if (geo && country && country !== geo.country) throw Error("Region mismatch");
    const route = { kind, name, country, geo, latencyMs, status: region?.state || "pending" };
    if (remote && Number.isSafeInteger(entry.exitIndex) && entry.exitIndex >= 0)
      route.exitIndex = entry.exitIndex;
    // Неизвестное оформление не влияет на решение о маршруте и регионе.
    const { key, icon, color } = entry.badge || {};
    const valid = (value) => typeof value === "string" && /^[a-z0-9-]{1,64}$/.test(value);
    if (typeof key === "string" && /^[A-F0-9]{32}$/.test(key) && valid(icon) && valid(color))
      route.badge = { key, icon, color };
    return route;
  }

  /**
   * Найти самую длинную подходящую ветку по границам доменных меток.
   * @param {Map} entries Индекс условий.
   * @param {string} host Имя без завершающей точки.
   * @returns {?Object} Условие или отсутствие совпадения.
   */
  function matched(entries, host) {
    while (host) {
      const match = entries.get(host);
      if (match) return match;
      const dot = host.indexOf(".");
      if (dot === -1) return null;
      host = host.slice(dot + 1);
    }
    return null;
  }

  /**
   * Собрать непересекающиеся ветки. У каждого узла исключаются ближайшие дочерние ветки.
   * Одинаковые выходы одного уровня можно зарегистрировать одним правилом Chrome.
   * @param {Object} fallback Назначение по умолчанию.
   * @param {Map} domains Сопоставления сайта и группы.
   * @returns {Object[]} Условия общие для страниц и заголовков.
   */
  function groupScopes(fallback, domains, exact) {
    const nested = [...domains.values()].sort((first, second) => first.name.length - second.name.length);
    const roots = [{ ...fallback, name: null, depth: 0, exclude: [] }];
    const processed = new Map();
    for (const entry of nested) {
      const suffix = entry.name.includes(".") ? entry.name.slice(entry.name.indexOf(".") + 1) : "";
      const parent = matched(processed, suffix) || roots[0];
      if (parent.route === entry.route) {
        processed.set(entry.name, parent);
        continue;
      }
      const node = { ...entry, depth: parent.depth + 1, exclude: [] };
      parent.exclude.push(entry.name);
      roots.push(node);
      processed.set(entry.name, node);
    }

    // requestDomains включает поддомены. В группе точных имён одна глубина и один выход.
    // Проверка числа меток в URL отсекает все поддомены сразу для всей группы.
    const groups = new Map();
    for (const entry of exact.values()) {
      const parent = matched(processed, entry.name) || roots[0];
      if (parent.route === entry.route || (!parent.route.geo && !entry.route.geo)) continue;
      if (!parent.exactExclude) parent.exactExclude = [];
      parent.exactExclude.push(entry.name);
      const labels = entry.name.split(".").length;
      const key = "full/" + labels + "/" + (entry.route.geo ? entry.position : "bypass");
      if (!groups.has(key)) groups.set(key, { hosts: [], labels, geo: entry.route.geo, exclude: [] });
      groups.get(key).hosts.push(entry.name);
    }
    for (const node of roots) {
      if (!node.route.geo) continue;
      const key = node.depth + "/" + node.position;
      if (!groups.has(key))
        groups.set(key, { include: node.name ? [] : null, exclude: [], geo: node.route.geo });
      const group = groups.get(key);
      if (node.name) group.include.push(node.name);
      group.exclude.push(...node.exclude);
      if (node.exactExclude) (group.exactExclude ??= []).push(...node.exactExclude);
    }
    return [...groups.values()];
  }

  /**
   * Проверить целый пакет до применения хотя бы одного заголовка.
   * @param {Object} packet Представление браузера из сетевого процесса.
   * @returns {Object} Индекс для вкладок и регионы для регистрируемых скриптов.
   */
  function parse(packet) {
    const { version, basis, routes, domains } = packet;
    if (
      ![2, 3].includes(version) ||
      !["always", "app", "default"].includes(basis) ||
      !Array.isArray(routes) ||
      !routes.length ||
      routes.length > 257 ||
      !Array.isArray(domains) ||
      domains.length > maxRules
    )
      throw Error("Unsupported projection");
    const targets = routes.map(readRoute);
    if (basis === "always" && (domains.length || !["direct", "pending"].includes(targets[0].kind)))
      throw Error("Invalid direct override");

    const index = new Map();
    const exact = new Map();
    for (const rule of domains) {
      if (!Array.isArray(rule) || rule.length !== (version === 3 ? 4 : 3)) throw Error("Domain rule");
      const [name, position, service, kind = "domain"] = rule;
      const target = kind === "full" ? exact : index;
      if (
        typeof name !== "string" ||
        !["full", "domain", "tld"].includes(kind) ||
        !validDnsName(name, kind === "domain") ||
        (kind === "tld" && name.includes(".")) ||
        /^\d+$/.test(name.split(".").at(-1)) ||
        name === "localhost" ||
        name.endsWith(".localhost") ||
        target.has(name) ||
        !Number.isInteger(position) ||
        !targets[position] ||
        !isLabel(service, 2048)
      )
        throw Error("Invalid condition");
      target.set(name, { name, service, position, kind, route: targets[position] });
    }
    const fallback = { position: 0, route: targets[0] };
    const groups = groupScopes(fallback, index, exact);
    const geo = groups.some((group) => group.geo) ? { groups, scoped: true, multi: true } : null;
    const state = geo
      ? "ready"
      : targets.every((route) => route.kind === "direct")
        ? "direct"
        : targets.some(
              (route) =>
                route.kind === "pending" ||
                (!route.geo && ["vpn", "proxy"].includes(route.kind) && route.status === "pending"),
            )
          ? "pending"
          : "unavailable";
    return { geo, fallback, index, exact, basis, state };
  }

  /**
   * Решение для текущего документа. Полный URL не хранится и не передаётся на компьютер.
   * @param {Object} policy Проверенный индекс Desktop.
   * @param {string} url Адрес обычной страницы.
   * @returns {?Object} Назначение, сайт и причина выбора.
   */
  function resolve(policy, url) {
    let site;
    try {
      const parsed = new URL(url);
      if (!/^https?:$/.test(parsed.protocol)) return null;
      site = parsed.hostname.toLowerCase().replace(/\.$/, "");
    } catch {
      return null;
    }

    const match = policy.exact.get(site) || matched(policy.index, site);
    let reason;
    if (match) {
      const full = match.kind === "full";
      reason = match.service
        ? (full ? "Точный хост " : "") + match.name + " входит в набор " + match.service + "."
        : full
          ? "Только точный хост " + match.name + "."
          : "Ручное правило для " + match.name + " и поддоменов.";
    } else {
      reason = {
        always: "Для Chrome задано «Всегда напрямую».",
        app: "Правило для Chrome. Более точного домена нет.",
        default: "Действует маршрут для остального трафика.",
      }[policy.basis];
    }
    return { site, reason, route: (match || policy.fallback).route };
  }

  /**
   * Подготовить публичные поля вкладки без внутренних ключей и координат.
   * @param {Object} policy Проверенные правила.
   * @param {string} url Адрес вкладки.
   * @param {string} state Состояние применения настроек в браузере.
   * @returns {Object} Состояние для окна расширения.
   */
  function describe(policy, url, state) {
    const result = resolve(policy, url);
    if (!result) return { status: "internal" };
    const { site, reason, route } = result;
    const type = {
      vpn: "VPN",
      proxy: "Прокси",
      blocked: "Остановлено",
      direct: "Напрямую",
      pending: "Проверка",
    }[route.kind];
    const expected = route.name + " · " + type;
    const card = { site, reason, expected, group: route.name, kind: route.kind };
    if (route.badge) card.badge = route.badge;
    if (route.latencyMs !== undefined) card.latencyMs = route.latencyMs;
    if (state === "error" || state === "ruleLimit") return { ...card, status: state };
    if (route.kind === "direct") return { ...card, status: "bypass" };
    if (route.kind === "blocked") return { ...card, status: "blocked" };
    if (!route.geo) return { ...card, status: route.status, exitCountry: route.country };
    if (state !== "ready") return { ...card, status: "pending" };
    const { country, locale, zone } = route.geo;
    return { ...card, status: "ready", country, locale, zone };
  }

  /**
   * Подготовить одинаковые приоритеты для PAC, прогноза и эмуляции региона.
   * @param {Object} settings Настройки самостоятельного режима без необходимости читать профили.
   * @returns {Object} Правила от наиболее точного к общему и служебное исключение для одного хоста.
   */
  function soloPolicy({ rules, autoRegion }) {
    const domains = rules.items
      .filter((rule) => rule.kind === "domain")
      .sort((a, b) => b.name.length - a.name.length);
    return { defaultProxy: rules.defaultProxy, domains, lookupHost: autoRegion ? "get.geojs.io" : null };
  }

  /**
   * Объяснить выбор PAC до подключения и во время работы.
   * @param {Object} policy Правила самостоятельного режима.
   * @param {string} site Имя хоста из URL вкладки.
   * @returns {{proxy: boolean, reason: string, explicit?: boolean}} Назначение и причина выбора.
   */
  function soloRoute({ defaultProxy, domains, lookupHost }, site) {
    const host = site.toLowerCase().replace(/\.$/, "");
    if (host === lookupHost) return { proxy: true, reason: "Проверка региона через прокси по IP (GeoJS)." };
    const rule = domains.find(({ name }) => host === name || host.endsWith("." + name));
    return rule
      ? { proxy: rule.proxy, explicit: true, reason: "Правило для " + rule.name + " и поддоменов." }
      : { proxy: defaultProxy, reason: "Маршрут по умолчанию." };
  }

  return { assemble, clear, parse, resolve, describe, soloPolicy, soloRoute, hostname };
})();
