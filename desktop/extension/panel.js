// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

/** @file Редактор профилей и доменных правил во всплывающем окне. */
"use strict";
(() => {
  /** Права запрашиваются после выбора самостоятельного режима. */
  const permissions = chrome.runtime.getManifest().optional_permissions;
  /** Последняя конфигурация без данных входа. */
  let state;

  /** Индекс редактируемой записи. Минус один означает создание нового профиля. */
  let editing = null;

  /** Не отправлять вторую команду во время сохранения первой. */
  let waiting = false;

  /**
   * Показать пояснение или скрыть сообщение об ошибке.
   * @param {string} [text] Текст ошибки.
   */
  function showError(text = "") {
    byId("error").hidden = !text;
    byId("error").textContent = text;
    if (text) window.scrollTo(0, 0);
  }

  /** Обновить подсказку для выбранного протокола. */
  function scheme() {
    const insecure = byId("scheme").value === "http";
    byId("tip").className = insecure ? "hint warn" : "hint";
    byId("tip").textContent = insecure
      ? "HTTP передаёт логин и пароль прокси без шифрования."
      : "Прокси должен поддерживать TLS и иметь действительный сертификат.";
  }

  /**
   * Открыть профиль или закрыть форму ввода.
   * @param {?number} index Индекс, −1 для добавления или null для закрытия.
   */
  function editor(index) {
    editing = index;
    const record = state?.profiles?.[index];
    byId("editor").hidden = index === null;
    byId("editorTitle").textContent = record ? "Изменить профиль" : "Новый профиль";
    byId("controls").hidden = index !== null;
    byId("profiles").parentElement.hidden = index !== null;
    byId("remove").hidden = !record;
    byId("cancel").hidden = !state?.profiles?.length;
    byId("remove").textContent = "Удалить";
    for (const id of ["login", "password", "name", "host", "port"]) byId(id).value = record?.[id] ?? "";
    byId("scheme").value = record?.scheme ?? "https";
    byId("storage").textContent = record
      ? "Если сервер, порт и протокол не менялись, оставьте оба поля пустыми, чтобы сохранить данные входа."
      : "Данные входа хранятся в зашифрованном виде в текущем профиле Chrome.";
    scheme();
    if (index !== null) byId("name").focus({ preventScroll: true });
    window.scrollTo(0, 0);
  }

  /**
   * Согласовать кнопки и поля с ответом фонового процесса.
   * @param {Object} snapshot Снимок состояния без данных входа.
   */
  function displayState(snapshot) {
    const changed = !state || state.mode !== snapshot.mode;
    state = snapshot;
    updateMode(snapshot);
    const solo = snapshot.mode === "solo";
    if (changed) editor(null);
    byId("standalone").hidden = !solo;
    byId("desktop").setAttribute("aria-pressed", String(!solo));
    byId("solo").setAttribute("aria-pressed", String(solo));
    byId("footer").textContent = solo
      ? "Только для Chrome. При подключении Desktop управление вернётся к нему."
      : "Подключением и маршрутами управляет Desktop.";
    if (!solo) return;
    const record = snapshot.profiles[snapshot.active];
    byId("profiles").replaceChildren(
      ...snapshot.profiles.map((item, index) => new Option(item.name, String(index))),
    );
    restoreSelection();
    byId("server").textContent = record
      ? record.scheme.toUpperCase() +
        "  ·  " +
        record.host +
        ":" +
        record.port +
        (record.scheme === "http" ? "  ·  Вход без шифрования" : "")
      : "";
    byId("toggle").textContent = snapshot.enabled ? "Отключить" : "Подключить";
    byId("toggle").dataset.active = String(snapshot.enabled);
    byId("count").textContent = snapshot.rules.items.length;
    renderRules(snapshot.rules.items);
    if (!record) editor(-1);
  }

  /** Вернуть поля к последнему подтверждённому выбору, сохранив ввод в редакторе профиля. */
  function restoreSelection() {
    if (state?.mode !== "solo") return;
    byId("profiles").selectedIndex = state.active;
    byId("defaultRoute").value = state.rules.defaultProxy ? "1" : "0";
    byId("rtc").value = state.rtc;
    byId("autoRegion").checked = state.autoRegion;
  }

  /**
   * Исключить новые команды до подтверждения записи, включая переключение режима.
   * @param {boolean} pending Ожидается ответ на изменение настроек.
   */
  function setWaiting(pending) {
    waiting = pending;
    byId("standalone").setAttribute("aria-busy", String(pending));
    for (const id of ["desktop", "solo", "save", "cancel", "remove"]) byId(id).disabled = pending;
    byId("toggle").disabled = pending || !state?.profiles?.[state.active];
    for (const control of document.querySelectorAll(
      "#routing input,#routing select,#routing button,#options select,#options input,#profiles,#edit,#add",
    ))
      control.disabled = pending || Boolean(state?.enabled);
  }

  /**
   * Построить строки правил с командами переноса и удаления.
   * @param {Object[]} items Правила в порядке редактора.
   */
  function renderRules(items) {
    byId("rules").replaceChildren();
    for (const { name, proxy } of items) {
      const row = document.createElement("div");
      row.className = "row";
      const text = document.createElement("span");
      text.textContent = name;
      const toggleRoute = document.createElement("button");
      toggleRoute.textContent = proxy ? "Через прокси" : "Напрямую";
      toggleRoute.setAttribute("aria-label", name + " · " + toggleRoute.textContent + ". Изменить маршрут");
      toggleRoute.className = "sub route" + (proxy ? " through" : "");
      toggleRoute.onclick = () => action("domain", { name, proxy: !proxy });
      const remove = document.createElement("button");
      remove.className = "square danger sub";
      remove.textContent = "×";
      remove.setAttribute("aria-label", "Удалить " + name);
      remove.onclick = () => action("domain", { name, remove: true });
      row.append(text, toggleRoute, remove);
      byId("rules").append(row);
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
    setWaiting(true);
    showError();
    try {
      const data = await chrome.runtime.sendMessage({ type: "solo", command, ...params });
      if (!data || data.error) {
        if (data?.current) displayState(data.current);
        else restoreSelection();
        showError(data?.error || "Проверьте расширение.");
        return;
      }
      if (["save", "remove"].includes(command)) editor(null);
      if (command === "domain") byId("domain").value = "";
      displayState(data);
    } catch {
      restoreSelection();
      showError("Chrome не ответил. Откройте расширение ещё раз.");
      return;
    } finally {
      setWaiting(false);
    }
    // Проверка вкладки независима от записи. Устаревший ответ отбросит check по номеру запроса.
    await check();
  }

  /**
   * Включить только тот профиль и маршрут, которые подтверждены службой и видны пользователю.
   * @returns {Promise<void>} Подтверждение переключения или пояснение о расхождении.
   */
  async function toggleConnection() {
    if (waiting || state?.mode !== "solo") return;
    if (state.enabled) return action("stop");
    const profile = state.profiles[state.active];
    const defaultProxy = state.rules.defaultProxy;
    if (
      !profile ||
      byId("profiles").selectedIndex !== state.active ||
      byId("defaultRoute").value !== (defaultProxy ? "1" : "0")
    ) {
      restoreSelection();
      showError("Выбор не подтверждён. Проверьте профиль и маршрут ещё раз.");
      return;
    }
    return action("start", { expected: { profile, defaultProxy } });
  }

  byId("desktop").onclick = () => action("mode", { mode: "desktop" });
  byId("solo").onclick = async () => {
    if (state?.mode === "solo") return;
    try {
      if (await chrome.permissions.request({ permissions })) await action("mode", { mode: "solo" });
      else showError("Для самостоятельного режима нужны дополнительные разрешения Chrome.");
    } catch {
      showError("Проверьте разрешения расширения в Chrome.");
    }
  };
  byId("add").onclick = () => editor(-1);
  byId("edit").onclick = () => editor(state.active);
  byId("cancel").onclick = () => {
    showError();
    editor(null);
  };
  byId("scheme").onchange = scheme;
  byId("remove").onclick = () => {
    if (byId("remove").textContent === "Удалить") byId("remove").textContent = "Точно?";
    else action("remove", { index: editing });
  };
  byId("save").onclick = () =>
    action("save", {
      index: editing,
      value: {
        name: byId("name").value,
        scheme: byId("scheme").value,
        host: byId("host").value,
        port: byId("port").value,
        username: byId("login").value,
        password: byId("password").value,
      },
    });
  byId("profiles").onchange = () => action("choose", { index: byId("profiles").selectedIndex });
  byId("editor").addEventListener("keydown", (event) => {
    if (event.isComposing) return;
    if (event.key === "Enter" && event.target instanceof HTMLInputElement) byId("save").click();
    if (event.key === "Escape" && !byId("cancel").hidden) {
      event.preventDefault();
      byId("cancel").click();
      byId("edit").focus();
    }
  });
  byId("toggle").onclick = toggleConnection;
  byId("defaultRoute").onchange = () => action("default", { proxy: byId("defaultRoute").value === "1" });
  byId("insert").onclick = () =>
    action("domain", { name: byId("domain").value, proxy: byId("target").value === "1" });
  byId("domain").onkeydown = (event) => {
    if (event.key === "Enter" && !event.isComposing) byId("insert").click();
  };
  byId("autoRegion").onchange = byId("rtc").onchange = () =>
    action("settings", { rtc: byId("rtc").value, autoRegion: byId("autoRegion").checked });
  for (const section of [byId("routing"), byId("options")]) {
    section.addEventListener("toggle", () => {
      if (!section.open) return;
      const behavior = window.matchMedia("(prefers-reduced-motion: reduce)").matches ? "instant" : "smooth";
      section.scrollIntoView({ block: "nearest", behavior });
    });
  }
  chrome.storage.onChanged.addListener((delta, area) => {
    if (area === "local" && delta.mode && !waiting) action("info");
  });
  action("info");
})();
