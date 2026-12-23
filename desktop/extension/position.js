// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

/** @file Посредник между запросом координат страницы и фоновым обработчиком. */
"use strict";

// Изолированный контекст. Сайт не может вызвать здесь Chrome API.
// Повторно проверяем разрешение до запроса координат и перед ответом.
(() => {
  const remove = Symbol.for("relative.browser.remove");
  globalThis[remove]?.();
  const eventName = "relative.browser-position-request";
  let active = true;

  /**
   * Повторно проверить разрешение и передать результат странице.
   * @param {CustomEvent} event Запрос с идентификатором вызова.
   * @returns {Promise<void>} Завершение обработки запроса.
   */
  async function handle(event) {
    if (!active || typeof event.detail !== "string" || !/^-?\d{1,10}$/.test(event.detail)) return;
    const id = Number(event.detail);
    let response = { id, denied: true };
    try {
      const status = await navigator.permissions.query({ name: "geolocation" });
      if (active && status.state === "granted" && globalThis.isSecureContext) {
        const coords = await chrome.runtime.sendMessage({ type: "position" });
        if (status.state === "granted") {
          response = coords
            ? { id, latitude: coords.latitude, longitude: coords.longitude, accuracy: coords.accuracy }
            : { id };
        }
      }
    } catch {
      /* Нет разрешения или расширение остановлено. */
    }
    if (active)
      document.dispatchEvent(
        new CustomEvent("relative.browser-position-result", { detail: JSON.stringify(response) }),
      );
  }
  document.addEventListener(eventName, handle);
  globalThis[remove] = () => {
    active = false;
    document.removeEventListener(eventName, handle);
    delete globalThis[remove];
  };
  return true;
})();
