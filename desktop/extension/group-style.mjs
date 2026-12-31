// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

/** @file Локальные подсказки для списков Chrome и совместимость со старым Desktop. */
import presets from "./appearance/group-styles.json" with { type: "json" };

export const icons = new Map(presets.icons.map((icon) => [icon.id, icon]));
export const colors = new Map(presets.colors.map((color) => [color.id, color]));
const words = new Map();
const items = new Map();
for (const rule of presets.rules) {
  for (const word of rule.words) words.set(word, rule);
  for (const item of rule.items) items.set(item, rule);
}

/** Сопоставить домен с наиболее точной категорией с учётом границ меток. */
function match(host) {
  while (host.includes(".")) {
    if (items.has(host)) return items.get(host);
    host = host.slice(host.indexOf(".") + 1);
  }
  return null;
}

/** Автоматический режим для двух списков доменов самостоятельного профиля Chrome. */
export function soloGroup({ proxy, explicit }, policy) {
  if (!explicit) return { key: "rest", name: "Остальной трафик", auto: presets.rest };
  const votes = new Map();
  for (const item of policy.domains) {
    if (item.proxy !== proxy) continue;
    const rule = match(item.name);
    if (rule) votes.set(rule, (votes.get(rule) || 0) + 1);
  }
  const [first, second] = [...votes].sort((a, b) => b[1] - a[1]);
  return {
    key: proxy ? "proxy" : "direct",
    name: proxy ? "Сайты через прокси" : "Сайты напрямую",
    auto: first && first[1] !== second?.[1] ? first[0] : presets.fallback,
  };
}

/** Старые версии Desktop передают только имя. Не сохранять название или адрес как ключ. */
export function desktopGroup(state) {
  if (!state.group) return null;
  const word = state.group.toLowerCase().split(/[^\p{L}\p{Nd}]+/u).find((token) => words.has(token));
  const suggested = state.group === "Остальной трафик" ? presets.rest : words.get(word) ?? presets.fallback;
  return { key: state.badge?.key, name: state.group, auto: resolve(state.badge, suggested) };
}

/** Разрешать только имена из встроенного набора, независимо для каждого параметра. */
export function resolve(value, auto) {
  return {
    icon: icons.has(value?.icon) ? value.icon : auto.icon,
    color: colors.has(value?.color) ? value.color : auto.color,
  };
}
