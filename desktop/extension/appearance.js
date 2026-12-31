// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

/** @file Локальное оформление строк. Ни путь SVG, ни CSS не поступают от моста. */
import { icons, colors, resolve, desktopGroup, soloGroup } from "./group-style.mjs";

const editor = byId("badgeEditor");
const routeIcon = byId("route").querySelector(".icon");
const original = routeIcon.firstElementChild.cloneNode(true);
const siteRow = byId("siteRow");
const siteGlobe = siteRow.firstElementChild.cloneNode(true);
let current;
let draft;
let panelHeight;

/** Хранилище принадлежит странице расширения, без истории вкладок и имён групп. */
function loadChoice(key) {
  try {
    return JSON.parse(localStorage.getItem("rp-badge:" + key)) || {};
  } catch {
    return {};
  }
}

function glyph(id) {
  const ns = "http://www.w3.org/2000/svg";
  const svg = document.createElementNS(ns, "svg");
  svg.setAttribute("viewBox", "0 0 24 24");
  svg.setAttribute("width", "20");
  svg.setAttribute("height", "20");
  svg.setAttribute("aria-hidden", "true");
  const path = document.createElementNS(ns, "path");
  path.setAttribute("d", icons.get(id).path);
  svg.append(path);
  return svg;
}

function draw(element, style) {
  const tone = colors.get(style.color).hex;
  element.style.color = tone;
  element.style.backgroundColor = tone + "20";
  element.dataset.icon = style.icon;
  element.dataset.color = style.color;
  element.replaceChildren(glyph(style.icon));
}

/** Не переносить уже открытый черновик на другую вкладку, группу или список. */
function update(state, mode) {
  const next = mode.solo
    ? state.site && soloGroup(desktopRoutes.soloRoute(mode.policy, state.site), mode.policy)
    : desktopGroup(state);
  if (!mode.solo || !next) siteRow.firstElementChild.replaceWith(siteGlobe);
  if (editor.open && current?.key !== next?.key) editor.close();
  current = next;
  byId("editBadge").hidden = !current?.key;
  if (!current) {
    routeIcon.replaceChildren(original);
    routeIcon.style.color = routeIcon.style.backgroundColor = "";
    delete routeIcon.dataset.icon;
    delete routeIcon.dataset.color;
    return;
  }
  const choice = current.key ? loadChoice(current.key) : {};
  const style = resolve(choice, current.auto);
  if (mode.solo) {
    const symbol = glyph(style.icon);
    symbol.setAttribute("width", "16");
    symbol.setAttribute("height", "16");
    symbol.style.color = colors.get(style.color).hex;
    siteRow.firstElementChild.replaceWith(symbol);
  } else draw(routeIcon, style);
  draw(byId("currentBadge"), style);
  byId("badgeScope").textContent = mode.solo
    ? current.name
    : choice.icon || choice.color
      ? "Настроено в Chrome"
      : "Как в Desktop";
}

/** Кнопки сохраняют фокус при выборе или фильтрации. */
function preview() {
  const style = resolve(draft, current.auto);
  const color = colors.get(style.color);
  draw(byId("badgePreview"), style);
  byId("badgeDescription").textContent = icons.get(style.icon).name + " · " + color.name;
  byId("badgeIcons").style.setProperty("--badge-tone", color.hex);
  for (const [field, id] of [["icon", "Icon"], ["color", "Color"]]) {
    byId("auto" + id).setAttribute("aria-pressed", String(!draft[field]));
    for (const button of byId("badge" + id + "s").children)
      button.setAttribute("aria-pressed", String(button.value === style[field]));
  }
}

function populate(list, options, field) {
  for (const item of options) {
    const button = document.createElement("button");
    button.value = item.id;
    button.title = item.name;
    button.setAttribute("aria-label", item.name);
    if (field === "icon") button.append(glyph(item.id));
    else {
      const swatch = document.createElement("span");
      swatch.style.backgroundColor = item.hex;
      button.append(swatch);
    }
    button.onclick = () => {
      draft[field] = item.id;
      preview();
    };
    list.append(button);
  }
}

function filter() {
  const query = byId("badgeSearch").value.trim().toLowerCase();
  let count = 0;
  for (const button of byId("badgeIcons").children) {
    button.hidden = !button.title.toLowerCase().includes(query) && !button.value.includes(query);
    if (!button.hidden) count++;
  }
  byId("noIcons").hidden = count > 0;
}

byId("editBadge").onclick = () => {
  if (!current?.key) return;
  if (!byId("badgeIcons").childElementCount) {
    populate(byId("badgeIcons"), icons.values(), "icon");
    populate(byId("badgeColors"), colors.values(), "color");
  }
  draft = resolve(loadChoice(current.key), {});
  byId("badgeName").textContent = current.name;
  byId("badgeSearch").value = "";
  filter();
  preview();
  panelHeight = document.body.style.getPropertyValue("--panel-height");
  openPanel("badgeEditor");
};
editor.addEventListener("close", () => {
  if (!editor.open && byId("sitePanel").open) document.body.style.setProperty("--panel-height", panelHeight);
});
byId("badgeSearch").oninput = filter;
byId("autoIcon").onclick = () => {
  delete draft.icon;
  preview();
};
byId("autoColor").onclick = () => {
  delete draft.color;
  preview();
};
byId("badgeReset").onclick = () => {
  draft = {};
  byId("badgeSearch").value = "";
  filter();
  preview();
};
byId("badgeSave").onclick = () => {
  if (!current?.key) return;
  const key = "rp-badge:" + current.key;
  try {
    if (draft.icon || draft.color) localStorage.setItem(key, JSON.stringify(draft));
    else localStorage.removeItem(key);
  } catch {
    const error = editor.querySelector(".alert");
    error.textContent = "Не удалось сохранить оформление в этом профиле Chrome.";
    error.hidden = false;
    return;
  }
  editor.close();
  update(profile, mode);
};
globalThis.groupAppearance = { update };
if (profile) update(profile, mode);
