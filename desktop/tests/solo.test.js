"use strict";
const vm = require("node:vm"),
  fs = require("node:fs"),
  path = require("node:path"),
  test = require("node:test");
const assert = require("node:assert/strict");
const read = (name) => fs.readFileSync(path.join(__dirname, "../extension", name), "utf8");
const manifest = JSON.parse(read("manifest.json"));
const profile = {
  name: "Рабочий",
  host: "proxy.test",
  scheme: "https",
  port: 8443,
  username: "demo",
  password: "sample_S3cret",
};
const valid = { country: "JP", zone: "Asia/Tokyo", latitude: 35, longitude: 140, accuracy: 10000 };
const origin = "chrome-extension://test/";
function event() {
  const listeners = new Set();
  return {
    addListener(f) {
      listeners.add(f);
    },
    emit(...a) {
      return [...listeners].map((f) => f(...a));
    },
  };
}
function storage() {
  const state = {};
  return {
    state,
    async get(keys) {
      return Object.fromEntries([keys].flat().map((k) => [k, state[k]]));
    },
    async set(o) {
      Object.assign(state, structuredClone(o));
    },
    async remove(keys) {
      for (const k of [keys].flat()) delete state[k];
    },
  };
}
function setting() {
  let value = null;
  return {
    async get() {
      return {
        value,
        levelOfControl: value ? "controlled_by_this_extension" : "controllable_by_this_extension",
      };
    },
    async set(s) {
      assert.equal(s.scope, "regular_only");
      value = s.value;
    },
    async clear() {
      value = null;
    },
    current: () => value,
  };
}
function env() {
  const channel = { onDisconnect: event(), onMessage: event() };
  const data = new Map(),
    scripts = new Map(),
    proxy = setting(),
    rtc = setting(),
    local = storage(),
    session = storage();
  let granted = false,
    fetches = 0,
    rules = [];
  const chrome = {
    action: { async setBadgeText() {}, async setBadgeBackgroundColor() {} },
    runtime: {
      id: "test",
      getManifest: () => structuredClone(manifest),
      getURL: (p) => origin + p,
      onMessage: event(),
      onStartup: event(),
      onInstalled: event(),
      connectNative: () => channel,
    },
    permissions: {
      onAdded: event(),
      onRemoved: event(),
      async contains(opts) {
        assert.deepEqual([...opts.permissions], manifest.optional_permissions);
        return granted;
      },
    },
    proxy: { settings: proxy },
    privacy: { network: { webRTCIPHandlingPolicy: rtc } },
    storage: { local, session },
    webRequest: { onAuthRequired: event() },
    alarms: { async get() {}, async clear() {}, async create() {}, onAlarm: event() },
    tabs: {
      async query() {
        return [];
      },
    },
    declarativeNetRequest: {
      async updateSessionRules(r) {
        rules = r.addRules;
      },
    },
    scripting: {
      async getRegisteredContentScripts({ ids }) {
        return ids.map((id) => scripts.get(id)).filter(Boolean);
      },
      async unregisterContentScripts({ ids }) {
        ids.forEach((id) => scripts.delete(id));
      },
      async registerContentScripts(items) {
        items.forEach((s) => scripts.set(s.id, s));
      },
      async updateContentScripts(items) {
        items.forEach((s) => scripts.set(s.id, s));
      },
    },
  };
  const ctx = vm.createContext({
    chrome,
    URL,
    AbortController,
    TextEncoder,
    TextDecoder,
    crypto: require("node:crypto").webcrypto,
    async fetch() {
      fetches++;
      return {
        ok: true,
        async json() {
          return { country_code: "JP", timezone: "Asia/Tokyo", latitude: "35", longitude: 140, accuracy: 10 };
        },
      };
    },
    indexedDB: {
      open() {
        const req = {
          result: {
            close() {},
            transaction() {
              const tx = {
                objectStore() {
                  return {
                    put(item, key) {
                      data.set(key, structuredClone(item));
                      queueMicrotask(() => tx.oncomplete());
                      return {};
                    },
                    get(key) {
                      queueMicrotask(() => tx.oncomplete());
                      return { result: data.get(key) };
                    },
                  };
                },
              };
              return tx;
            },
          },
        };
        queueMicrotask(() => req.onsuccess());
        return req;
      },
    },
    importScripts(...names) {
      for (const name of names) vm.runInContext(read(name), ctx);
    },
    setTimeout() {
      return 1;
    },
    clearTimeout() {},
  });
  vm.runInContext(read("worker.js"), ctx);
  const api = (command, args = {}) =>
    new Promise((resolve) => {
      chrome.runtime.onMessage.emit(
        { type: "solo", command, ...args },
        { id: "test", url: origin + "popup.html" },
        (v) => resolve(structuredClone(v)),
      );
    });
  const auth = (id, extra = {}) =>
    new Promise((resolve) => {
      chrome.webRequest.onAuthRequired.emit(
        { isProxy: true, requestId: id, challenger: { host: "proxy.test", port: 8443 }, ...extra },
        (v) => resolve(structuredClone(v)),
      );
    });
  return {
    api,
    proxy,
    rtc,
    channel,
    auth,
    chrome,
    data,
    local,
    session,
    scripts,
    grant() {
      granted = true;
      chrome.permissions.onAdded.emit({ permissions: manifest.optional_permissions });
    },
    async create() {
      this.grant();
      assert.equal((await api("mode", { mode: "solo" })).mode, "solo");
      const s = await api("save", { index: -1, value: profile });
      assert.equal(s.profiles.length, 1);
      return s;
    },
    get fetches() {
      return fetches;
    },
    get rules() {
      return rules;
    },
  };
}
test("Desktop is default. Explicit permission gate and no background lookup or proxy", async () => {
  const e = env();
  assert.equal((await e.api("info")).mode, "desktop");
  assert.ok((await e.api("mode", { mode: "solo" })).error);
  assert.equal(e.proxy.current(), null);
  assert.equal(e.fetches, 0);
  let answered = false;
  e.chrome.runtime.onMessage.emit(
    { type: "solo", command: "save" },
    { id: "test", url: "https://site.test/" },
    () => (answered = true),
  );
  assert.equal(answered, false);
});
test("Encrypted local profiles and exact PAC suffix priority without inline credentials", async () => {
  const e = env(),
    s = await e.create();
  assert.equal(s.profiles[0].password, undefined);
  assert.equal(s.profiles[0].username, undefined);
  assert.equal(e.data.get("proxy").key.extractable, false);
  assert.ok(!JSON.stringify([e.local.state, e.session.state]).includes(profile.password));
  assert.ok((await e.api("save", { index: -1, value: profile })).error);
  assert.ok(
    (
      await e.api("save", {
        index: 0,
        value: { ...profile, host: "different.test", username: "", password: "" },
      })
    ).error,
  );
  await e.api("domain", { name: "https://example.org/a", proxy: false });
  await e.api("domain", { name: "*.x.example.org", proxy: true });
  await e.api("domain", { name: "пример.рф", proxy: false });
  assert.ok((await e.api("domain", { name: "bad host" })).error);
  assert.equal((await e.api("start")).enabled, true);
  const p = e.proxy.current().pacScript;
  assert.ok(p.mandatory);
  assert.ok(!p.data.includes(profile.username) && !p.data.includes(profile.password));
  const resolve = vm.runInNewContext(p.data + ";FindProxyForURL");
  assert.equal(resolve("", "a.EXAMPLE.org."), "DIRECT");
  assert.equal(resolve("", "x.example.org"), "HTTPS proxy.test:8443");
  assert.equal(resolve("", "notexample.org"), "HTTPS proxy.test:8443");
  assert.equal(resolve("", "xn--e1afmkfd.xn--p1ai"), "DIRECT");
  assert.ok((await e.api("remove", { index: 0 })).error);
  assert.equal(e.fetches, 0);
  assert.equal(e.rtc.current(), "disable_non_proxied_udp");
  await e.api("mode", { mode: "desktop" });
  assert.equal(e.proxy.current(), null);
  assert.equal(e.rtc.current(), null);
});
test("Only a matching authentication request for our current proxy gets a credential. Repeated 407 locks", async () => {
  const e = env();
  await e.create();
  await e.api("start");
  assert.deepEqual(await e.auth("a", { isProxy: false }), {});
  assert.deepEqual(await e.auth("a", { incognito: true }), {});
  assert.deepEqual(await e.auth("a", { challenger: { host: "other.org", port: 8443 } }), {});
  assert.deepEqual(await e.auth("a"), {
    authCredentials: { username: profile.username, password: profile.password },
  });
  assert.deepEqual(await e.auth("a"), { cancel: true });
  assert.deepEqual(await e.auth("b"), { cancel: true });
  await e.api("stop");
  assert.deepEqual(await e.auth("c"), {});
});
test("Opt-in region and direct site exceptions, WebRTC, release standalone proxy when Desktop starts", async () => {
  const e = env();
  await e.create();
  await e.api("settings", { rtc: "block", autoRegion: true });
  await e.api("domain", { name: "example.org", proxy: false });
  await e.api("start");
  await new Promise((r) => setImmediate(r));
  assert.ok(e.scripts.has("block-rtc"));
  assert.equal(e.fetches, 1);
  assert.equal(e.rules[0].condition.excludedRequestDomains[0], "example.org");
  e.channel.onMessage.emit({ state: "ready", ...valid });
  assert.equal((await e.api("info")).mode, "desktop");
  assert.equal(e.proxy.current(), null);
  assert.equal(e.rtc.current(), null);
  assert.ok(!e.scripts.has("block-rtc"));
  assert.ok((await e.api("mode", { mode: "solo" })).error);
});

test("Profile edits stay ordered and popup snapshots never expose login fields", async () => {
  const client = env();
  await client.create();
  const second = { ...profile, name: "Home", host: "second.test" };
  const [saved, selected] = await Promise.all([
    client.api("save", { index: -1, value: second }),
    client.api("choose", { index: 0 }),
  ]);
  assert.equal(saved.active, 1);
  assert.equal(selected.active, 0);
  assert.deepEqual(Object.keys(selected.profiles[1]).sort(), ["host", "name", "port", "scheme"]);
  assert.ok((await client.api("choose", { index: 2 })).error);
  assert.ok((await client.api("settings", { rtc: "invalid" })).error);
  const remaining = await client.api("remove", { index: 0 });
  assert.equal(remaining.active, 0);
  assert.deepEqual(
    remaining.profiles.map((item) => item.name),
    ["Home"],
  );
});

test("A proxy change during a challenge prevents credentials from being returned", async () => {
  const client = env();
  await client.create();
  await client.api("start");
  const save = client.session.set;
  client.session.set = async (value) => {
    await save(value);
    await client.proxy.clear();
  };
  assert.deepEqual(await client.auth("changed"), { cancel: true });
  assert.ok((await client.api("info")).error);
  assert.equal((await client.api("info")).enabled, false);
});

test("Standalone PAC and region agree on nested exceptions without reordering saved rules", async () => {
  const client = env();
  await client.create();
  await client.api("settings", { rtc: "off", autoRegion: true });
  await client.api("default", { proxy: false });
  const rules = [
    { name: "files.example.org", proxy: false },
    { name: "example.org", proxy: true },
    { name: "private.files.example.org", proxy: true },
  ];
  for (const rule of rules) await client.api("domain", rule);
  const started = await client.api("start");
  await new Promise((resolve) => setImmediate(resolve));
  assert.deepEqual(
    started.rules.items.map(({ name }) => name),
    rules.map(({ name }) => name),
  );
  const resolve = vm.runInNewContext(client.proxy.current().pacScript.data + ";FindProxyForURL");
  for (const [site, expected] of [
    ["example.org", true],
    ["cdn.files.example.org", false],
    ["a.private.files.example.org", true],
    ["notexample.org", false],
  ]) {
    let status;
    client.chrome.runtime.onMessage.emit(
      { type: "status", url: "https://" + site + "/" },
      { id: "test", url: origin + "popup.html" },
      (reply) => (status = reply.status),
    );
    assert.equal(status, expected ? "ready" : "bypass");
    assert.equal(resolve("", site), expected ? "HTTPS proxy.test:8443" : "DIRECT");
  }
  assert.equal(resolve("", "get.geojs.io"), "HTTPS proxy.test:8443");
  await client.api("stop");
  assert.equal((await client.api("start")).enabled, true);
});

test("Replacing and removing a normalized domain preserves the standalone activation gate", async () => {
  const client = env();
  await client.create();
  await client.api("default", { proxy: false });
  await client.api("domain", { name: "*.Example.org", proxy: false });
  assert.ok((await client.api("start")).error);
  const result = await client.api("domain", { name: "https://example.org/a", proxy: true });
  assert.deepEqual(result.rules.items, [{ kind: "domain", name: "example.org", proxy: true }]);
  assert.equal((await client.api("start")).enabled, true);
  assert.ok((await client.api("domain", { name: "example.org", remove: true })).error);
  await client.api("stop");
  const empty = await client.api("domain", { name: "example.org", remove: true });
  assert.deepEqual(empty.rules.items, []);
  assert.ok((await client.api("start")).error);
});
