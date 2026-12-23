// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

/** @file Редактор профилей и доменных правил во всплывающем окне. */
"use strict";
(() => {
  /**
   * Найти элемент панели по идентификатору.
   * @param {string} id Идентификатор элемента.
   * @returns {HTMLElement} Элемент панели.
   */
  const $ = (id) => document.getElementById(id);
  const permissions = chrome.runtime.getManifest().optional_permissions;
  let state,
    editing = null,
    waiting = false;

  /**
   * Показать пояснение или скрыть сообщение об ошибке.
   * @param {string} [text] Текст ошибки.
   */
  function showError(text = "") {
    $("error").hidden = !text;
    $("error").textContent = text;
    if (text) window.scrollTo(0, 0);
  }

  /** Обновить подсказку для выбранного протокола. */
  function scheme() {
    const insecure = $("scheme").value === "http";
    $("tip").className = insecure ? "hint warn" : "hint";
    $("tip").textContent = insecure
      ? "HTTP передаёт логин и пароль прокси без шифрования."
      : "Прокси должен поддерживать TLS и иметь действительный сертификат.";
  }

  /**
   * Открыть профиль или закрыть форму ввода.
   * @param {?number} i Индекс, −1 для добавления или null для закрытия.
   */
  function editor(i) {
    editing = i;
    const p = state?.profiles?.[i];
    $("editor").hidden = i === null;
    $("controls").hidden = i !== null;
    $("profiles").parentElement.hidden = i !== null;
    $("remove").hidden = !p;
    $("cancel").hidden = !state?.profiles?.length;
    $("remove").textContent = "Удалить";
    for (const id of ["login", "password", "name", "host", "port"]) $(id).value = p?.[id] ?? "";
    $("scheme").value = p?.scheme ?? "https";
    $("storage").textContent = p
      ? "Если сервер, порт и протокол не менялись, оставьте оба поля пустыми, чтобы сохранить данные входа."
      : "Данные входа хранятся в зашифрованном виде в текущем профиле Chrome.";
    scheme();
    if (i !== null) $("name").focus();
  }

  /**
   * Согласовать кнопки и поля с ответом фонового процесса.
   * @param {Object} s Снимок состояния без данных входа.
   */
  function displayState(s) {
    const changed = !state || state.mode !== s.mode;
    state = s;
    const solo = s.mode === "solo";
    if (changed) editor(null);
    $("standalone").hidden = !solo;
    $("desktop").setAttribute("aria-pressed", String(!solo));
    $("solo").setAttribute("aria-pressed", String(solo));
    $("footer").textContent = solo
      ? "Прокси работает только в Chrome. Если Desktop сообщит о подключении, управление вернётся к нему."
      : "Профили и маршруты настраиваются в Desktop.";
    if (!solo) return;
    const p = s.profiles[s.active];
    $("profiles").replaceChildren(...s.profiles.map((x, i) => new Option(x.name, String(i))));
    $("profiles").selectedIndex = s.active;
    $("server").textContent = p
      ? p.scheme.toUpperCase() +
        "  ·  " +
        p.host +
        ":" +
        p.port +
        (p.scheme === "http" ? "  ·  Вход без шифрования" : "")
      : "";
    $("toggle").textContent = s.enabled ? "Отключить" : "Подключить";
    $("toggle").disabled = !p;
    $("defaultRoute").value = s.rules.defaultProxy ? "1" : "0";
    $("count").textContent = s.rules.items.length;
    $("rtc").value = s.rtc;
    $("autoRegion").checked = s.autoRegion;
    renderRules(s.rules.items);
    for (const el of document.querySelectorAll(
      "#routing input,#routing select,#routing button,#options select,#options input,#profiles,#edit,#add",
    ))
      el.disabled = s.enabled;
    if (!p) editor(-1);
  }

  /**
   * Построить строки правил с командами переноса и удаления.
   * @param {Object[]} items Правила в порядке редактора.
   */
  function renderRules(items) {
    $("rules").replaceChildren();
    for (const { name, proxy } of items) {
      const row = document.createElement("div");
      row.className = "row";
      const text = document.createElement("span");
      text.textContent = name;
      const btn = document.createElement("button");
      btn.textContent = proxy ? "Через прокси" : "Напрямую";
      btn.className = "sub route" + (proxy ? " through" : "");
      btn.onclick = () => action("domain", { name, proxy: !proxy });
      const x = document.createElement("button");
      x.className = "square danger sub";
      x.textContent = "×";
      x.setAttribute("aria-label", "Удалить " + name);
      x.onclick = () => action("domain", { name, remove: true });
      row.append(text, btn, x);
      $("rules").append(row);
    }
  }

  /**
   * Отправить команду и обновить интерфейс после ответа.
   * @param {string} command Код действия.
   * @param {Object} [params] Параметры команды.
   * @returns {Promise<void>} Завершение обработки ответа.
   */
  async function action(command, params = {}) {
    if (waiting) return;
    waiting = true;
    showError();
    try {
      const data = await chrome.runtime.sendMessage({ type: "solo", command, ...params });
      if (!data || data.error) {
        showError(data?.error || "Проверьте расширение.");
        return;
      }
      if (["save", "remove"].includes(command)) editor(null);
      if (command === "domain") $("domain").value = "";
      displayState(data);
      await check();
    } catch {
      showError("Chrome не ответил. Откройте расширение ещё раз.");
    } finally {
      waiting = false;
    }
  }
  $("desktop").onclick = () => action("mode", { mode: "desktop" });
  $("solo").onclick = async () => {
    if (state?.mode === "solo") return;
    try {
      if (await chrome.permissions.request({ permissions })) await action("mode", { mode: "solo" });
      else showError("Для самостоятельного режима нужны дополнительные разрешения Chrome.");
    } catch {
      showError("Проверьте разрешения расширения в Chrome.");
    }
  };
  $("add").onclick = () => editor(-1);
  $("edit").onclick = () => editor(state.active);
  $("cancel").onclick = () => {
    showError();
    editor(null);
  };
  $("scheme").onchange = scheme;
  $("remove").onclick = () => {
    if ($("remove").textContent === "Удалить") $("remove").textContent = "Точно?";
    else action("remove", { index: editing });
  };
  $("save").onclick = () =>
    action("save", {
      index: editing,
      value: {
        name: $("name").value,
        scheme: $("scheme").value,
        host: $("host").value,
        port: $("port").value,
        username: $("login").value,
        password: $("password").value,
      },
    });
  $("profiles").onchange = () => action("choose", { index: $("profiles").selectedIndex });
  $("toggle").onclick = () => action(state.enabled ? "stop" : "start");
  $("defaultRoute").onchange = () => action("default", { proxy: $("defaultRoute").value === "1" });
  $("insert").onclick = () => action("domain", { name: $("domain").value, proxy: $("target").value === "1" });
  $("domain").onkeydown = (e) => {
    if (e.key === "Enter") $("insert").click();
  };
  $("autoRegion").onchange = $("rtc").onchange = () =>
    action("settings", { rtc: $("rtc").value, autoRegion: $("autoRegion").checked });
  chrome.storage.onChanged.addListener((delta, area) => {
    if (area === "local" && delta.mode && !waiting) action("info");
  });
  action("info");
})();
