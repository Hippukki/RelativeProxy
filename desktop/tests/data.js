// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

/** @file Генерация и проверка локальных справочников стран и часовых поясов. */
"use strict";

// Перед началом загрузки страницы Chrome умеет запускать только файлы из расширения.
// Один файл задаёт страну, ещё один — пояс. Здесь можно проверить каждый из них.
const fs = require("node:fs");
const path = require("node:path");
const assert = require("node:assert/strict");
const dir = path.join(__dirname, "../extension/data");

/**
 * Построить содержимое файла с единственной константой.
 * @param {string} key Вид справочника.
 * @param {string} value Код страны или имя зоны.
 * @returns {string} Исходный текст скрипта.
 */
function source(key, value) {
  return 'globalThis[Symbol.for("relative.browser.' + key + '")] = ' + JSON.stringify(value) + ";\n";
}

/** Создать локальные скрипты по данным системного справочника зон. */
function generate() {
  /**
   * Прочитать файл системной базы часовых поясов.
   * @param {string} name Имя файла.
   * @returns {string[]} Строки файла.
   */
  const read = (name) => fs.readFileSync("/usr/share/zoneinfo/" + name, "utf8").split("\n");
  const countries = new Set(
    read("iso3166.tab")
      .filter((x) => /^[A-Z]{2}\s/.test(x))
      .map((x) => x.slice(0, 2)),
  );
  countries.add("XK");
  const zones = new Set(["UTC", ...Intl.supportedValuesOf("timeZone")]);
  for (const line of read("tzdata.zi")) {
    const [type, name, alias] = line.split(/\s+/);
    const zone = type === "Z" ? name : type === "L" ? alias : "";
    if (/^[A-Za-z_]+(\/[A-Za-z0-9_+-]+)+$/.test(zone)) zones.add(zone);
  }
  for (const [key, values] of [
    ["country", countries],
    ["zone", zones],
  ]) {
    fs.mkdirSync(path.join(dir, key), { recursive: true });
    for (const value of values) {
      fs.writeFileSync(path.join(dir, key, value.replaceAll("/", "~") + ".js"), source(key, value));
    }
  }
}

/**
 * Собрать флаги Windows и Chrome в сетку по двум буквам кода страны.
 * Только для --flags нужны country-flag-icons@1.6.20 и @resvg/resvg-js@2.6.2.
 */
function generateFlags() {
  const { Resvg } = require("@resvg/resvg-js");
  const icons = path.dirname(require.resolve("country-flag-icons/package.json"));
  const width = 54,
    height = 36;
  const tiles = fs.readdirSync(path.join(dir, "country")).map((file) => {
    const code = path.basename(file, ".js");
    const x = (code.charCodeAt(1) - 65) * width;
    const y = (code.charCodeAt(0) - 65) * height;
    const svg = fs.readFileSync(path.join(icons, "3x2", code + ".svg"), "base64");
    return `<image x="${x}" y="${y}" width="${width}" height="${height}" href="data:image/svg+xml;base64,${svg}"/>`;
  });
  const sheet = `<svg xmlns="http://www.w3.org/2000/svg" width="${26 * width}" height="${26 * height}">${tiles.join("")}</svg>`;
  const image = new Resvg(sheet, { font: { loadSystemFonts: false } }).render();
  fs.writeFileSync(path.join(dir, "../flags.png"), image.asPng());
  fs.copyFileSync(path.join(icons, "LICENSE"), path.join(dir, "../flags-LICENSE.txt"));
}

/** Сверить имена файлов и значения констант в обоих справочниках. */
function verify() {
  assert.deepEqual(fs.readdirSync(dir).sort(), ["country", "zone"]);
  for (const key of ["country", "zone"]) {
    const files = fs.readdirSync(path.join(dir, key));
    assert.ok(files.length > 200);
    for (const file of files) {
      assert.match(
        file,
        key === "country" ? /^[A-Z]{2}\.js$/ : /^(UTC|[A-Za-z_]+(?:~[A-Za-z0-9_+-]+)+)\.js$/,
      );
      const value = file.slice(0, -3).replaceAll("~", "/");
      assert.equal(fs.readFileSync(path.join(dir, key, file), "utf8"), source(key, value), file);
    }
  }
}
if (require.main === module) {
  if (process.argv[2] === "--generate") generate();
  verify();
  if (process.argv[2] === "--flags") generateFlags();
}
module.exports = verify;
