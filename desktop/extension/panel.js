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

  /** Черновик живёт до закрытия панели. Исходный снимок нужен для проверки перед записью. */
  let draft = [];
  const forms = ["editor", "ruleEditor", "optionsEditor", "confirmMode"];

  /** Обновить подсказку для выбранного протокола. */
  function scheme() {
    const insecure = byId("http").checked;
    byId("tip").className = insecure ? "hint warn" : "hint";
    byId("tip").textContent = insecure
      ? "HTTP передаёт логин и пароль прокси без шифрования."
      : "Прокси должен поддерживать TLS и иметь действительный сертификат.";
  }

  /**
   * Заполнить только публичные свойства профиля. Пароль никогда не возвращается из хранилища.
   * @param {number} index Индекс, −1 для добавления.
   */
  function editor(index) {
    editing = index;
    const record = state.profiles[index];
    byId("editorTitle").textContent = record ? "Изменить профиль" : "Новый профиль";
    byId("remove").hidden = !record;
    byId("remove").textContent = "Удалить";
    for (const id of ["login", "password", "name", "host", "port"]) byId(id).value = record?.[id] ?? "";
    byId(record?.scheme === "http" ? "http" : "https").checked = true;
    byId("storage").textContent = record
      ? "Если сервер, порт и протокол не менялись, оставьте оба поля пустыми, чтобы сохранить данные входа."
      : "Данные входа хранятся в зашифрованном виде в текущем профиле Chrome.";
    scheme();
    openPanel("editor");
  }

  /** Вернуть подтверждённые значения после отказа от черновика или ошибки выбора. */
  function restoreSelection() {
    if (state?.mode !== "solo") return;
    byId("profiles").selectedIndex = state.active;
    byId("defaultRoute").value = state.rules.defaultProxy ? "1" : "0";
    byId("rtc").value = state.rtc;
    byId("autoRegion").checked = state.autoRegion;
  }

  /**
   * Обновить общедоступные сведения. При смене режима закрыть устаревшие формы.
   * @param {Object} snapshot Снимок без полей авторизации.
   */
  function displayState(snapshot) {
    const changed = !state || state.mode !== snapshot.mode;
    state = snapshot;
    updateMode(snapshot);
    const solo = snapshot.mode === "solo";
    if (changed) {
      for (const id of forms) if (byId(id).open) byId(id).close();
    }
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
    byId("profileRow").hidden = !record;
    byId("server").hidden = !record;
    byId("server").textContent = record
      ? record.scheme.toUpperCase() +
        "  ·  " +
        record.host +
        ":" +
        record.port +
        (record.scheme === "http" ? "  ·  Вход без шифрования" : "")
      : "";
    byId("connectLabel").textContent = snapshot.enabled
      ? "Отключить"
      : record
        ? "Подключить"
        : "Создать профиль";
    byId("toggle").dataset.active = String(snapshot.enabled);
    byId("count").textContent = snapshot.rules.items.length;
    byId("routingSummary").textContent = snapshot.rules.defaultProxy
      ? "По умолчанию через прокси"
      : "По умолчанию напрямую";
    const rtc = { udp: "без прямого UDP", block: "блокировка", off: "как в Chrome" }[snapshot.rtc];
    byId("regionSummary").textContent =
      (snapshot.autoRegion ? "Регион по IP" : "Регион Chrome") + " · WebRTC " + rtc;
    if (!record && changed) editor(-1);
  }

  /**
   * Изменять настройки можно только до подключения. Отложенный ответ о вкладке не блокирует форму.
   * @param {boolean} pending Ожидается ответ на команду.
   */
  function setWaiting(pending) {
    waiting = pending;
    byId("standalone").setAttribute("aria-busy", String(pending));
    for (const id of [
      "desktop",
      "solo",
      "toggle",
      "routing",
      "options",
      "save",
      "scheme",
      "remove",
      "toDesktop",
      "addCurrent",
    ])
      byId(id).disabled = pending;
    for (const control of document.querySelectorAll(
      "#profiles,#edit,#add,#defaultRoute,#newRule input,#newRule select,#newRule button,#rules button,#autoRegion,#rtc,#saveRules,#saveOptions",
    ))
      control.disabled = pending || Boolean(state?.enabled);
    for (const id of forms)
      for (const close of byId(id).querySelectorAll("[data-close]")) close.disabled = pending;
  }

  /** Отрисовать черновик с доступными с клавиатуры переключателями и удалением. */
  function renderRules() {
    byId("rules").replaceChildren();
    byId("rules").hidden = draft.length === 0;
    byId("emptyRules").hidden = draft.length > 0;
    for (const item of draft) {
      const row = document.createElement("div");
      row.className = "row";
      const text = document.createElement("span");
      text.textContent = item.name;
      const toggleRoute = document.createElement("button");
      const update = () => {
        toggleRoute.textContent = item.proxy ? "Через прокси" : "Напрямую";
        toggleRoute.setAttribute(
          "aria-label",
          item.name + " · " + toggleRoute.textContent + (state.enabled ? "" : ". Изменить маршрут"),
        );
        toggleRoute.className = "sub route" + (item.proxy ? " through" : "");
      };
      update();
      toggleRoute.disabled = state.enabled;
      toggleRoute.onclick = () => {
        item.proxy = !item.proxy;
        update();
      };
      row.append(text, toggleRoute);
      if (!state.enabled) {
        const remove = document.createElement("button");
        remove.className = "square danger sub";
        remove.textContent = "×";
        remove.setAttribute("aria-label", "Удалить " + item.name);
        remove.onclick = () => {
          draft = draft.filter((other) => other !== item);
          renderRules();
          byId("domain").focus();
        };
        row.append(remove);
      }
      byId("rules").append(row);
    }
  }

  /**
   * Открыть локальные правила без сохранения при редактировании.
   * @param {boolean} [useSite] Подставить текущий домен в форму.
   * @param {string[]} [additions] Домены для предварительного просмотра с маршрутом сайта.
   */
  function rules(useSite = false, additions = []) {
    if (byId("reloadHint").hidden === false) {
      byId("reloadHint").scrollIntoView({ block: "nearest" });
      return;
    }
    restoreSelection();
    draft = state.rules.items.map((row) => ({ ...row }));
    if (additions.length) {
      const proxy = desktopRoutes.soloRoute(mode.policy, profile.site).proxy;
      draft = draft.filter((item) => !additions.includes(item.name));
      draft.unshift(...additions.map((name) => ({ kind: "domain", name, proxy })));
    }
    byId("rulesLocked").hidden = !state.enabled;
    byId("newRule").hidden = state.enabled;
    byId("saveRules").hidden = state.enabled;
    byId("ruleEditor").querySelector("[data-close].sub").textContent = state.enabled ? "Закрыть" : "Отмена";
    byId("domain").value = useSite && !state.enabled ? desktopRoutes.hostname(profile?.site, true) : "";
    byId("target").value = state.rules.defaultProxy ? "0" : "1";
    renderRules();
    openPanel("ruleEditor");
    if (byId("domain").value) byId("domain").focus();
  }

  /** Нормализация адреса совпадает с проверкой в фоновой службе. */
  function insert() {
    if (waiting || state.enabled) return;
    const name = desktopRoutes.hostname(byId("domain").value, true);
    if (!name) return showError("Введите домен или ссылку на сайт.");
    if (draft.some((item) => item.name === name))
      return showError("Этот сайт уже в списке. Нажмите на направление, чтобы изменить его.");
    if (draft.length >= maxDomains) return showError(`Можно добавить до ${maxDomains} сайтов.`);
    showError();
    draft.unshift({ kind: "domain", name, proxy: byId("target").value === "1" });
    byId("domain").value = "";
    renderRules();
    byId("domain").focus();
  }

  /**
   * Последовательно подтвердить действие в фоновой службе и обновить только принятый снимок.
   * @param {string} command Команда самостоятельного режима.
   * @param {Object} [params] Параметры команды.
   * @returns {Promise<void>} Состояние после обработки.
   */
  async function action(command, params = {}) {
    if (waiting) return;
    setWaiting(true);
    showError();
    try {
      const edit = ["rules", "settings", "save", "remove", "choose"].includes(command);
      const data = await chrome.runtime.sendMessage({
        type: "solo",
        command,
        ...params,
        ...(edit ? { before: state } : {}),
      });
      if (!data || data.error) {
        if (data?.current) {
          for (const id of forms) if (byId(id).open) byId(id).close();
          displayState(data.current);
          void check();
        } else if (command === "choose") restoreSelection();
        showError(data?.error || "Проверьте расширение.");
        return;
      }
      if (edit) for (const id of forms) if (byId(id).open) byId(id).close();
      displayState(data);
    } catch {
      if (command === "choose") restoreSelection();
      showError("Chrome не ответил. Откройте расширение ещё раз.");
      return;
    } finally {
      setWaiting(false);
    }
    await check();
  }

  /**
   * Подключить именно профиль и правила, показанные пользователю в момент нажатия.
   * @returns {Promise<void>} Состояние после переключения или показа редактора.
   */
  async function toggleConnection() {
    if (waiting || state?.mode !== "solo") return;
    if (state.enabled) return action("stop");
    const profile = state.profiles[state.active];
    if (!profile) return editor(-1);
    const { defaultProxy, items } = state.rules;
    if (
      byId("profiles").selectedIndex !== state.active ||
      byId("defaultRoute").value !== (defaultProxy ? "1" : "0")
    ) {
      restoreSelection();
      showError("Выбор не подтверждён. Проверьте профиль и маршрут ещё раз.");
      return;
    }
    return action("start", {
      expected: { profile, defaultProxy, items, rtc: state.rtc, autoRegion: state.autoRegion },
    });
  }

  for (const id of forms) {
    const panel = byId(id);
    panel.addEventListener("cancel", (event) => {
      if (waiting) event.preventDefault();
    });
    panel.addEventListener("close", () => {
      if (panel.open) return;
      if (id === "editor") {
        editing = null;
        for (const field of ["name", "host", "port", "login", "password"]) byId(field).value = "";
      }
      if (id === "ruleEditor") {
        draft = [];
        byId("domain").value = "";
        byId("rules").replaceChildren();
      }
      restoreSelection();
    });
  }

  byId("desktop").onclick = () => {
    if (state?.mode !== "solo") return;
    if (state.enabled) openPanel("confirmMode");
    else action("mode", { mode: "desktop" });
  };
  byId("toDesktop").onclick = () => action("mode", { mode: "desktop" });
  byId("solo").onclick = async () => {
    if (waiting || state?.mode === "solo") return;
    try {
      if (await chrome.permissions.request({ permissions })) await action("mode", { mode: "solo" });
      else showError("Для самостоятельного режима нужны дополнительные разрешения Chrome.");
    } catch {
      showError("Проверьте разрешения расширения в Chrome.");
    }
  };

  byId("add").onclick = () => editor(-1);
  byId("edit").onclick = () => editor(state.active);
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
        scheme: byId("http").checked ? "http" : "https",
        host: byId("host").value,
        port: byId("port").value,
        username: byId("login").value,
        password: byId("password").value,
      },
    });
  byId("profiles").onchange = () => action("choose", { index: byId("profiles").selectedIndex });
  byId("editor").addEventListener("keydown", (event) => {
    if (!event.isComposing && event.key === "Enter" && event.target instanceof HTMLInputElement)
      byId("save").click();
  });
  byId("toggle").onclick = toggleConnection;
  /** Подготовить изменения без записи в хранилище и без переключения прокси. */
  globalThis.draftTabDomains = (hosts) => {
    if (!state || state.mode !== "solo" || state.enabled || waiting || !byId("reloadHint").hidden)
      return "Для редактирования отключите прокси и повторите проверку.";
    const names = new Set([...state.rules.items.map((item) => item.name), ...hosts]);
    if (names.size > maxDomains) return `Можно добавить до ${maxDomains} сайтов.`;
    rules(false, hosts);
  };
  byId("routing").onclick = () => rules();
  byId("addCurrent").onclick = () => {
    byId("sitePanel").close();
    rules(true);
  };
  byId("fillSite").onclick = () => {
    byId("domain").value = desktopRoutes.hostname(profile?.site, true);
    byId("domain").focus();
  };
  byId("insert").onclick = insert;
  byId("domain").onkeydown = (event) => {
    if (event.key === "Enter" && !event.isComposing) insert();
  };
  byId("saveRules").onclick = () => {
    if (byId("reloadHint").hidden === false) return showError(byId("reloadHint").textContent.trim());
    if (byId("domain").value.trim()) return showError("Нажмите «Добавить» или очистите поле домена.");
    return action("rules", { rules: { defaultProxy: byId("defaultRoute").value === "1", items: draft } });
  };
  byId("options").onclick = () => {
    restoreSelection();
    byId("optionsLocked").hidden = !state.enabled;
    byId("saveOptions").hidden = state.enabled;
    byId("optionsEditor").querySelector("[data-close].sub").textContent = state.enabled
      ? "Закрыть"
      : "Отмена";
    openPanel("optionsEditor");
  };
  byId("saveOptions").onclick = () =>
    action("settings", { rtc: byId("rtc").value, autoRegion: byId("autoRegion").checked });
  chrome.storage.onChanged.addListener((delta, area) => {
    if (area === "local" && delta.mode && !waiting) action("info");
  });
  action("info");
})();
