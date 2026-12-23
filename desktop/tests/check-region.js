// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

/** @file Локальная диагностическая страница для проверки региона без внешнего сервера. */
"use strict";

// Самостоятельная локальная проверка. Ничего не пишет на диск и не пересылает.
const http = require("node:http");

/** Отправить исходные настройки языка и времени из Web Worker. */
function readWorker() {
  const { locale, timeZone } = Intl.DateTimeFormat().resolvedOptions();
  self.postMessage({ languages: navigator.languages.join(", "), locale, timeZone });
}

/** Показать настройки вкладки и подключить ручную проверку координат. */
function readPage() {
  /**
   * Обновить ячейку страницы.
   * @param {string} id Идентификатор ячейки.
   * @param {string} value Отображаемое значение.
   */
  const write = (id, value) => {
    document.getElementById(id).textContent = value;
  };
  const options = Intl.DateTimeFormat().resolvedOptions();
  write("language", navigator.languages.join(", "));
  write("locale", options.locale);
  write("zone", options.timeZone);
  write("date", new Date().toLocaleString());
  write("rtc", typeof window.RTCPeerConnection);

  /** Отметить недоступные показатели Web Worker. */
  const unavailable = () => {
    for (const id of ["workerLanguage", "workerLocale", "workerZone"]) write(id, "Недоступно");
  };
  try {
    const worker = new Worker("/worker.js");
    worker.onmessage = ({ data }) => {
      write("workerLanguage", data.languages);
      write("workerLocale", data.locale);
      write("workerZone", data.timeZone);
      worker.terminate();
    };
    worker.onerror = () => {
      unavailable();
      worker.terminate();
    };
  } catch {
    unavailable();
  }
  document.getElementById("button").onclick = () => {
    write("geo", "Запрашиваю разрешение…");
    if (!navigator.geolocation) return write("geo", "В этой вкладке нет доступа к геолокации.");
    navigator.geolocation.getCurrentPosition(
      ({ coords }) => {
        write(
          "geo",
          [coords.latitude.toFixed(4), coords.longitude.toFixed(4)].join(", ") +
            " · ±" +
            Math.round(coords.accuracy) +
            " м",
        );
      },
      () => write("geo", "Позиция недоступна или разрешение отклонено."),
      { maximumAge: 0, timeout: 10000 },
    );
  };
}

/**
 * Подготовить локальный HTTP-сервер проверки региона.
 * @returns {http.Server} Сервер до начала прослушивания.
 */
function checkServer() {
  const server = http.createServer((req, res) => {
    res.setHeader("Cache-Control", "no-store");
    res.setHeader(
      "Content-Security-Policy",
      "default-src 'none'; script-src 'self'; worker-src 'self'; style-src 'self'; base-uri 'none'; frame-ancestors 'none'; form-action 'none'",
    );
    if (req.method !== "GET" || req.headers.host !== "127.0.0.1:" + server.address().port) {
      res.writeHead(403).end();
      return;
    }
    if (req.url === "/check.js") {
      res.writeHead(200, { "Content-Type": "text/javascript; charset=utf-8" });
      res.end("(" + readPage.toString() + ")()");
    } else if (req.url === "/worker.js") {
      res.writeHead(200, { "Content-Type": "text/javascript; charset=utf-8" });
      res.end("(" + readWorker.toString() + ")()");
    } else if (req.url === "/check.css") {
      res.writeHead(200, { "Content-Type": "text/css; charset=utf-8" });
      res.end(`body{max-width:740px;margin:4vh auto;padding:16px;font:16px/1.5 system-ui;color:#172541}
        h1{font-size:26px;letter-spacing:-.4px}p{color:#52647e}
        dl{display:grid;grid-template-columns:40% 60%;margin:18px 0;background:#f4f7fc;border-radius:12px;padding:12px}
        dt,dd{margin:0;padding:6px;overflow-wrap:anywhere}dd{font-weight:600}
        table{width:100%;border-spacing:0;text-align:left;table-layout:fixed;border:1px solid #dfe5f1;border-radius:12px;overflow:hidden}
        th,td{font-size:15px;overflow-wrap:anywhere;padding:10px 12px}
        thead{background:#203f94;color:white}td{background:#eff5ff}td+td{background:#f4f7fc}
        tbody tr+tr>*{border-top:1px solid #dfe5f1}
        button{background:#2045bd;color:#fff;padding:12px 16px;border:0;border-radius:8px;cursor:pointer;font:inherit}`);
    } else if (req.url === "/") {
      const language = (req.headers["accept-language"] || "—").replace(/[^a-zA-Z0-9.,;= *-]/g, "");
      res.writeHead(200, { "Content-Type": "text/html; charset=utf-8" });
      res.end(`<!doctype html><html lang="ru"><head><meta charset="utf-8">
        <title>Relative Proxy · Проверка региона</title><link rel="stylesheet" href="/check.css">
        <script defer src="/check.js"></script></head><body>
        <h1>Проверка региона в этой вкладке</h1>
        <p>Дождитесь определения региона в расширении и обновите страницу. Сервер работает на этом компьютере. Внешний IP здесь не проверяется.</p>
        <table><thead><tr><th>Параметр</th><th>Страница</th><th>Web Worker</th></tr></thead>
        <tbody>
        <tr><th>Языки</th><td id="language"></td><td id="workerLanguage">…</td></tr>
        <tr><th>Локаль Intl</th><td id="locale"></td><td id="workerLocale">…</td></tr>
        <tr><th>Часовой пояс</th><td id="zone"></td><td id="workerZone">…</td></tr>
        </tbody></table>
        <p>Web Worker выполняет код отдельно от страницы. Здесь он показывает исходные настройки браузера. Разница в этих столбцах ничего не говорит об IP.</p>
        <dl><dt>Accept-Language</dt><dd>${language}</dd>
        <dt>Местное время</dt><dd id="date"></dd>
        <dt>RTCPeerConnection</dt><dd id="rtc"></dd></dl>
        <p>Координаты появятся только на этой странице. Если эмуляция не активна, Chrome может показать реальное местоположение. Для проверки достаточно разового разрешения.</p>
        <button id="button">Проверить геолокацию</button>
        <p id="geo" role="status"></p></body></html>`);
    } else res.writeHead(404).end();
  });
  return server;
}

if (require.main === module) {
  const server = checkServer();
  server.listen(0, "127.0.0.1", () =>
    console.log(
      "Откройте в профиле с расширением http://127.0.0.1:" +
        server.address().port +
        "/\nДля завершения нажмите Ctrl+C.",
    ),
  );
}
module.exports = checkServer;
