// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

/** @file Адаптер региональных настроек страницы с восстановлением исходных свойств. */
"use strict";

// Загружается в MAIN. Только локальные файлы с кодом страны и именем зоны.
// Логин, пароль, адрес прокси и объект ответа GeoJS сюда не передаются.
(() => {
  const remove = Symbol.for("relative.browser.remove");
  const countryKey = Symbol.for("relative.browser.country");
  const zoneKey = Symbol.for("relative.browser.zone");
  const country = globalThis[countryKey],
    zone = globalThis[zoneKey];
  delete globalThis[countryKey];
  delete globalThis[zoneKey];
  if (typeof globalThis[remove] === "function") globalThis[remove]();
  if (!/^[A-Z]{2}$/.test(country) || typeof zone !== "string") return false;

  const originalDate = Date,
    proto = originalDate.prototype;
  const parse = originalDate.parse,
    getTime = proto.getTime;
  const language = new Intl.Locale("und-" + country).maximize().language;
  const locale = language + "-" + country;
  const languages = Object.freeze([locale, language]);
  const unpatch = [];
  let active = true;

  /**
   * Заменить свойство и запомнить способ восстановления.
   * @param {Object} obj Изменяемый объект.
   * @param {string} key Ключ свойства.
   * @param {PropertyDescriptor} descriptor Новый дескриптор.
   */
  function replace(obj, key, descriptor) {
    const prior = Object.getOwnPropertyDescriptor(obj, key);
    Object.defineProperty(obj, key, {
      configurable: true,
      enumerable: prior?.enumerable ?? false,
      ...descriptor,
    });
    unpatch.push(() => {
      const current = Object.getOwnPropertyDescriptor(obj, key);
      if (!current || current.value !== descriptor.value || current.get !== descriptor.get) return;
      if (prior) Object.defineProperty(obj, key, prior);
      else delete obj[key];
    });
  }

  /**
   * Установить заменяемый метод объекта.
   * @param {Object} obj Объект-носитель.
   * @param {string} key Имя метода.
   * @param {Function} value Реализация.
   */
  const method = (obj, key, value) => replace(obj, key, { value, writable: true });

  /** Остановить обработчики и вернуть свойства, которые страница не меняла. */
  function reset() {
    active = false;
    for (const restore of unpatch.reverse()) {
      try {
        restore();
      } catch {
        /* Свойство уже мог изменить сам сайт. */
      }
    }
    if (globalThis[remove] === reset) delete globalThis[remove];
  }

  // Используем системную базу IANA браузера для нужной даты, включая переходы на летнее время.
  const day = 86400000;
  const offsetFmt = new Intl.DateTimeFormat("en-US", { timeZone: zone, timeZoneName: "longOffset" });
  const nameFmt = new Intl.DateTimeFormat("en-US", { timeZone: zone, timeZoneName: "long" });

  /**
   * Извлечь представление часового пояса для даты.
   * @param {Intl.DateTimeFormat} fmt Формат даты.
   * @param {number} ms Время Unix в миллисекундах.
   * @returns {string} Имя или смещение часового пояса.
   */
  function zoneName(fmt, ms) {
    return fmt.formatToParts(ms).find((x) => x.type === "timeZoneName")?.value || "GMT";
  }
  let lastTime, lastDelta;

  /**
   * Вычислить смещение выбранной зоны для заданного момента.
   * @param {number} ms Время Unix в миллисекундах.
   * @returns {number} Смещение от UTC в миллисекундах.
   */
  function delta(ms) {
    if (!Number.isFinite(ms)) return NaN;
    if (ms === lastTime) return lastDelta;
    const match = /^GMT([+-])(\d\d):(\d\d)(?::(\d\d))?$/.exec(zoneName(offsetFmt, ms));
    lastTime = ms;
    lastDelta = match
      ? (match[1] === "-" ? -1 : 1) * (match[2] * 3600 + match[3] * 60 + Number(match[4] || 0)) * 1000
      : 0;
    return lastDelta;
  }

  /**
   * Перенести местные компоненты времени в поля UTC.
   * @param {Date} date Исходный момент.
   * @returns {Date} Вспомогательная дата для чтения компонентов.
   */
  function localDate(date) {
    const ms = getTime.call(date);
    return new originalDate(ms + delta(ms));
  }
  // Разрешение двусмысленного часа по правилам Date: ранний при повторе,
  // перенос вперёд на длину интервала при пропущенном часе.
  /**
   * Преобразовать местное время в момент с учётом перевода часов.
   * @param {number} wall Местные компоненты, записанные как UTC.
   * @returns {number} Время Unix в миллисекундах.
   */
  function instant(wall) {
    if (!Number.isFinite(wall) || Math.abs(wall) > 8640000000000000) return NaN;
    const a = delta(Math.max(-8640000000000000, wall - day));
    const b = delta(Math.min(8640000000000000, wall + day));
    if (a === b || delta(wall - a) === a) return wall - a;
    if (delta(wall - b) === b) return wall - b;
    return Math.max(wall - a, wall - b);
  }

  /**
   * Разобрать дату с учётом явно заданной зоны.
   * @param {string} text Исходная дата.
   * @returns {number} Время Unix или NaN при ошибке.
   */
  function parseLocal(text) {
    const input = String(text).trim();
    // Дата без времени по стандарту уже UTC. Явное смещение тоже оставляем.
    if (/^(?:\d{4}|[+-]\d{6})-\d\d-\d\d[Tt ]\d\d:\d\d(?::\d\d(?:\.\d+)?)?$/.test(input)) {
      return instant(parse(input.replace(/[ t]/, "T") + "Z"));
    }
    return parse(input);
  }

  /**
   * Дополнить число ведущим нулём.
   * @param {number} n Часть даты или времени.
   * @returns {string} Запись минимум из двух цифр.
   */
  function pad(n) {
    return String(n).padStart(2, "0");
  }

  /**
   * Сформировать местную дату и время для методов Date.
   * @param {Date} date Исходная дата.
   * @param {string} [which] Ограничение вывода датой или временем.
   * @returns {string} Отформатированная дата или время.
   */
  function asString(date, which) {
    const ms = getTime.call(date);
    if (!Number.isFinite(ms)) return "Invalid Date";
    const local = localDate(date),
      offset = delta(ms) / 60000,
      minutes = Math.abs(Math.trunc(offset));
    const weekday = ["Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat"][local.getUTCDay()];
    const month = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"][
      local.getUTCMonth()
    ];
    const year = local.getUTCFullYear();
    const d = [
      weekday,
      month,
      pad(local.getUTCDate()),
      (year < 0 ? "-" : "") + String(Math.abs(year)).padStart(4, "0"),
    ].join(" ");
    if (which === "date") return d;
    const clock = [local.getUTCHours(), local.getUTCMinutes(), local.getUTCSeconds()].map(pad).join(":");
    const time =
      clock +
      " GMT" +
      (offset < 0 ? "-" : "+") +
      pad(Math.floor(minutes / 60)) +
      pad(minutes % 60) +
      " (" +
      zoneName(nameFmt, ms) +
      ")";
    return which === "time" ? time : d + " " + time;
  }

  /**
   * Подставить локаль региона при отсутствии явного выбора.
   * @param {unknown} value Запрошенные локали.
   * @returns {unknown} Явный выбор или локаль региона.
   */
  const useLocale = (value) =>
    value === undefined || (Array.isArray(value) && !value.length) ? locale : value;

  /**
   * Добавить часовой пояс при его отсутствии.
   * @param {Object} [options] Настройки форматирования.
   * @returns {?Object} Настройки для Intl.DateTimeFormat.
   */
  function optionsWithZone(options) {
    if (options === null || options?.timeZone !== undefined) return options;
    return Object.create(options === undefined ? null : Object(options), {
      timeZone: { value: zone, enumerable: true },
    });
  }

  /** Настроить локальные операции Date с сохранением поведения UTC. */
  function installTime() {
    method(originalDate, "parse", parseLocal);
    const dateProxy = new Proxy(originalDate, {
      /**
       * Получить текущую дату при вызове Date без оператора new.
       * @returns {string} Местная дата и время.
       */
      apply() {
        return asString(new originalDate());
      },

      /**
       * Создать дату с учётом выбранного часового пояса.
       * @param {Function} target Исходный конструктор.
       * @param {Array} args Аргументы вызова.
       * @param {Function} newTarget Фактический конструктор.
       * @returns {Date} Экземпляр даты.
       */
      construct(target, args, newTarget) {
        if (args.length >= 2) args = [instant(originalDate.UTC(...args))];
        else if (typeof args[0] === "string") args = [parseLocal(args[0])];
        return Reflect.construct(target, args, newTarget);
      },
    });
    method(globalThis, "Date", dateProxy);
    method(proto, "constructor", dateProxy);
    method(proto, "getTimezoneOffset", function () {
      const ms = getTime.call(this);
      return Number.isNaN(ms) ? NaN : Math.trunc(-delta(ms) / 60000) || 0;
    });
    for (const name of ["FullYear", "Month", "Date", "Day", "Hours", "Minutes", "Seconds", "Milliseconds"]) {
      const getter = proto["getUTC" + name],
        setter = proto["setUTC" + name];
      method(proto, "get" + name, function () {
        return getter.call(localDate(this));
      });
      if (setter)
        method(proto, "set" + name, function (...args) {
          return proto.setTime.call(this, instant(setter.apply(localDate(this), args)));
        });
    }
    method(proto, "getYear", function () {
      return this.getFullYear() - 1900;
    });
    method(proto, "setYear", function (year) {
      const n = Number(year);
      return this.setFullYear(n >= 0 && n < 100 ? 1900 + Math.trunc(n) : n);
    });
    method(proto, "toDateString", function () {
      return asString(this, "date");
    });
    method(proto, "toTimeString", function () {
      return asString(this, "time");
    });
    method(proto, "toString", function () {
      return asString(this);
    });
    for (const key of ["toLocaleDateString", "toLocaleTimeString", "toLocaleString"]) {
      const format = proto[key];
      method(proto, key, function (locales, options) {
        return format.call(this, useLocale(locales), optionsWithZone(options));
      });
    }
  }

  /** Применить языковые настройки к navigator и Intl. */
  function installLanguage() {
    replace(navigator, "language", { get: () => locale });
    replace(navigator, "languages", { get: () => languages });
    for (const name of [
      "DateTimeFormat",
      "NumberFormat",
      "Collator",
      "ListFormat",
      "PluralRules",
      "RelativeTimeFormat",
      "DisplayNames",
      "Segmenter",
      "DurationFormat",
    ]) {
      const original = Intl[name];
      if (!original) continue;

      /**
       * Подставить только недостающие параметры Intl.
       * @param {Array} args Аргументы конструктора.
       * @returns {Array} Аргументы с локалью и часовым поясом по умолчанию.
       */
      function defaults(args) {
        args[0] = useLocale(args[0]);
        if (name === "DateTimeFormat") args[1] = optionsWithZone(args[1]);
        return args;
      }
      method(
        Intl,
        name,
        new Proxy(original, {
          /**
           * Вызвать функцию Intl с локалью по умолчанию.
           * @param {Function} target Исходная функция.
           * @param {Object} receiver Получатель вызова.
           * @param {Array} args Аргументы вызова.
           * @returns {Object} Результат вызова Intl.
           */
          apply(target, receiver, args) {
            return Reflect.apply(target, receiver, defaults(args));
          },

          /**
           * Создать форматтер с параметрами региона.
           * @param {Function} target Конструктор Intl.
           * @param {Array} args Аргументы.
           * @param {Function} newTarget Фактический конструктор.
           * @returns {Object} Экземпляр Intl.
           */
          construct(target, args, newTarget) {
            return Reflect.construct(target, defaults(args), newTarget);
          },
        }),
      );
    }
    for (const type of [Number, BigInt]) {
      const format = type.prototype.toLocaleString;
      method(type.prototype, "toLocaleString", function (locales, options) {
        return format.call(this, useLocale(locales), options);
      });
    }
  }

  /** Подключить обработчики получения координат после разрешения пользователя. */
  function installPosition() {
    const geo = navigator.geolocation;
    if (!geo || !navigator.permissions) return;
    const originalGet = geo.getCurrentPosition.bind(geo);
    const originalClear = geo.clearWatch.bind(geo);
    const requests = new Map();
    const firstId = 1000000000;
    let sequence = firstId;
    const response = "relative.browser-position-result";

    /**
     * Завершить запрос геолокации с ошибкой.
     * @param {number} id Номер запроса.
     * @param {number} code Код ошибки Geolocation API.
     */
    function fail(id, code) {
      const call = requests.get(id);
      if (!call) return;
      clearTimeout(call.timer);
      requests.delete(id);
      const message = ["", "Permission denied", "Position unavailable", "Timeout expired"][code];
      if (typeof call.error === "function")
        call.error({ code, message, PERMISSION_DENIED: 1, POSITION_UNAVAILABLE: 2, TIMEOUT: 3 });
    }

    /**
     * Проверить ответ из изолированного контекста и завершить запрос.
     * @param {CustomEvent} event Событие с ответом в JSON.
     */
    function receive(event) {
      if (!active || typeof event.detail !== "string") return;
      let reply;
      try {
        reply = JSON.parse(event.detail);
      } catch {
        return;
      }
      const id = reply?.id,
        call = requests.get(id);
      if (!call?.waiting) return;
      if (reply.denied) return fail(id, 1);
      const { latitude, longitude, accuracy } = reply;
      if (
        ![latitude, longitude, accuracy].every(Number.isFinite) ||
        Math.abs(latitude) > 90 ||
        Math.abs(longitude) > 180 ||
        accuracy < 0
      )
        return fail(id, 2);
      clearTimeout(call.timer);
      requests.delete(id);
      call.success(makePosition(latitude, longitude, accuracy));
    }

    /**
     * Собрать неизменяемый результат геолокации.
     * @param {number} latitude Широта в градусах.
     * @param {number} longitude Долгота в градусах.
     * @param {number} accuracy Радиус точности в метрах.
     * @returns {Object} Координаты и метка времени.
     */
    function makePosition(latitude, longitude, accuracy) {
      const fields = {
        latitude,
        longitude,
        accuracy,
        altitude: null,
        altitudeAccuracy: null,
        heading: null,
        speed: null,
      };
      const coords = Object.freeze({ ...fields, toJSON: () => ({ ...fields }) });
      const timestamp = originalDate.now();
      return Object.freeze({ coords, timestamp, toJSON: () => ({ coords: coords.toJSON(), timestamp }) });
    }
    document.addEventListener(response, receive);
    unpatch.push(() => {
      document.removeEventListener(response, receive);
      for (const call of requests.values()) clearTimeout(call.timer);
      requests.clear();
    });

    /**
     * Запросить разрешение и зарегистрировать ожидание координат.
     * @param {Function} success Обработчик координат.
     * @param {Function} [error] Обработчик отказа.
     * @param {PositionOptions} [options] Ограничения запроса.
     * @returns {number} Идентификатор для отмены наблюдения.
     */
    function request(success, error, options) {
      if (typeof success !== "function") throw new TypeError("Expected a geolocation callback");
      const id = ++sequence;
      const call = { success, error, waiting: false };
      requests.set(id, call);
      if (!active || !globalThis.isSecureContext) {
        setTimeout(() => fail(id, active ? 1 : 2), 0);
        return id;
      }

      /** Запросить координаты у расширения для действующего вызова. */
      const ask = () => {
        if (!active || !requests.has(id)) return;
        call.waiting = true;
        call.timer = setTimeout(() => fail(id, 2), 5000);
        document.dispatchEvent(new CustomEvent("relative.browser-position-request", { detail: String(id) }));
      };
      // При уже выданном разрешении не обращаемся к датчикам устройства.
      // При prompt используем обычный запрос Chrome. Ответ устройства игнорируем.
      navigator.permissions
        .query({ name: "geolocation" })
        .then((status) => {
          if (!active || !requests.has(id)) return;
          if (status.state === "granted") return ask();
          if (status.state !== "prompt") return fail(id, 1);
          originalGet(
            ask,
            (err) => {
              if (err.code === 1) return fail(id, 1);
              if (status.state === "granted") return ask();
              fail(id, err.code === 3 ? 3 : 2);
            },
            { enableHighAccuracy: false, maximumAge: 0, timeout: options?.timeout ?? 10000 },
          );
        })
        .catch(() => fail(id, 2));
      return id;
    }
    method(geo, "getCurrentPosition", function (success, error, options) {
      request(success, error, options);
    });
    // Координаты IP статичны в пределах одной загрузки страницы.
    method(geo, "watchPosition", request);
    method(geo, "clearWatch", function (id) {
      if (Number(id) <= firstId || Number(id) > sequence) return originalClear(id);
      clearTimeout(requests.get(Number(id))?.timer);
      requests.delete(Number(id));
    });
  }
  try {
    installPosition();
    installTime();
    installLanguage();
    Object.defineProperty(globalThis, remove, { value: reset, configurable: true });
    return true;
  } catch {
    reset();
    return false;
  }
})();
