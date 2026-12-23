// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

/** @file Хранилище профилей и правил в IndexedDB текущего профиля Chrome. */
"use strict";

// Только фоновый обработчик расширения. Профили и правила хранятся как один зашифрованный пакет.
// Ключ хранится в том же профиле. Доступ к профилю позволяет использовать ключ.
/** Хранилище данных самостоятельного режима. */
const vault = (() => {
  const storeName = "credentials";
  const slot = "proxy";
  const encoder = new TextEncoder();

  /**
   * Открыть базу и при первом запуске создать хранилище.
   * @returns {Promise<IDBDatabase>} Подключение к IndexedDB.
   */
  function open() {
    return new Promise((resolve, reject) => {
      const request = indexedDB.open("proxy-login", 1);
      request.onupgradeneeded = () => request.result.createObjectStore(storeName);
      request.onerror = () => reject(request.error);
      request.onsuccess = () => resolve(request.result);
    });
  }

  // Дожидаемся фиксации транзакции. Шифрование выполняется вне транзакции.
  /**
   * Выполнить операцию и дождаться фиксации транзакции.
   * @param {IDBTransactionMode} mode Режим доступа.
   * @param {Function} operation Функция создания запроса.
   * @returns {Promise} Результат запроса после фиксации.
   */
  async function access(mode, operation) {
    const db = await open();
    try {
      return await new Promise((resolve, reject) => {
        const tx = db.transaction(storeName, mode);
        tx.onabort = () => reject(tx.error || new Error("Storage unavailable"));
        const request = operation(tx.objectStore(storeName));
        tx.oncomplete = () => resolve(request.result);
      });
    } finally {
      db.close();
    }
  }

  /**
   * Зашифровать и сохранить единый пакет настроек.
   * @param {Object} bundle Профили, правила и параметры расширения.
   * @returns {Promise<void>} Завершение записи.
   */
  async function save(bundle) {
    const key = await crypto.subtle.generateKey({ name: "AES-GCM", length: 256 }, false, [
      "encrypt",
      "decrypt",
    ]);
    const iv = crypto.getRandomValues(new Uint8Array(12));
    const plain = encoder.encode(JSON.stringify(bundle));
    try {
      const data = await crypto.subtle.encrypt({ name: "AES-GCM", iv }, key, plain);
      await access("readwrite", (store) => store.put({ key, iv, data }, slot));
    } finally {
      plain.fill(0);
    }
  }

  /**
   * Прочитать и расшифровать настройки браузера.
   * @returns {Promise<Object>} Сохранённый пакет или начальные настройки.
   */
  async function read() {
    const entry = await access("readonly", (store) => store.get(slot));
    if (!entry)
      return {
        version: 1,
        profiles: [],
        active: 0,
        rules: { defaultProxy: true, items: [] },
        rtc: "udp",
        autoRegion: false,
      };
    const bytes = await crypto.subtle.decrypt({ name: "AES-GCM", iv: entry.iv }, entry.key, entry.data);
    try {
      return JSON.parse(new TextDecoder().decode(bytes));
    } finally {
      new Uint8Array(bytes).fill(0);
    }
  }
  return { save, read };
})();
