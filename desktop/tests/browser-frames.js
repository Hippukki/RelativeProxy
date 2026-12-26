// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

/** @file Чтение демонстрационных сообщений Native Messaging от тестового процесса Windows. */
"use strict";

const assert = require("node:assert/strict");
const { execFileSync } = require("node:child_process");

/**
 * Разобрать поток сообщений .NET с четырёхбайтовой длиной каждого кадра.
 * @param {boolean} large Добавить 1850 доменов, чтобы снимок занял несколько кадров.
 * @returns {Object[]} Сообщения, подготовленные для передачи фоновому обработчику Chrome.
 */
function desktopFrames(large, catalog = false) {
  const command = catalog ? "--catalog-frames" : large ? "--large-browser-frames" : "--browser-frames";
  return readFrames(command, large);
}

function categoryFrames() {
  return readFrames("--category-frames", true);
}

function readFrames(command, large) {
  const data = execFileSync("dotnet", [process.env.REGION_TEST_DLL, command]);
  const frames = [];
  for (let offset = 0; offset < data.length; ) {
    assert.ok(offset + 4 <= data.length, "Incomplete native message header");
    const length = data.readUInt32LE(offset);
    offset += 4;
    assert.ok(length > 0 && length <= 49152);
    assert.ok(offset + length <= data.length, "Incomplete native message");
    frames.push(JSON.parse(data.subarray(offset, offset + length).toString("utf8")));
    offset += length;
  }
  assert.ok(frames.length > 0);
  assert.equal(frames.length > 1, large);
  return frames;
}

module.exports = { desktopFrames, categoryFrames };
