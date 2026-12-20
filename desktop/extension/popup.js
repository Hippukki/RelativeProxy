"use strict";
const byId = (id) => document.getElementById(id);
const messages = {
  standby: ["Отключено", "Выберите профиль для подключения."],
  proxy: ["Прокси включён", "Трафик Chrome идёт по заданным правилам. Регион браузера сохранён."],
  badLogin: [
    "Ошибка входа",
    "Прокси повторно запросил авторизацию. Отключите прокси и проверьте логин и пароль.",
  ],
  direct: ["Прямое подключение", "Для Chrome в Desktop выбран прямой маршрут."],
  bypass: [
    "Прямой маршрут сайта",
    "Сайт использует регион браузера. После изменения маршрута обновите вкладку.",
  ],
  starting: ["Проверяем связь…", "Ожидаем ответ клиента."],
  unlinked: [
    "Нужна связь с Desktop",
    "В Desktop откройте «Регион Chrome» и включите связь. Затем нажмите «Повторить».",
  ],
  desktop_off: ["Ожидаем Desktop", "Запустите Relative Proxy Desktop. Пока действует регион браузера."],
  offline: ["Туннель отключён", "Подключитесь в Desktop. Расширение определит регион по IP прокси."],
  pending: ["Определяем регион…", "Ждём подтверждения внешнего IP и часового пояса."],
  unavailable: ["Регион недоступен", "До следующей проверки сайты используют регион браузера."],
  mismatch: [
    "Регион не совпал",
    "IP или страна изменились во время проверки. Проверьте ротацию IP на прокси.",
  ],
  ready: ["Регион включён", "Обновите открытые вкладки. Координаты определены по IP и могут быть неточными."],
  error: ["Ошибка расширения", "Разрешите расширению доступ к сайтам в Chrome и обновите вкладки."],
};
let last,
  profile,
  revision = 0;
function display(state) {
  const key = JSON.stringify(state);
  if (last === key) return;
  last = key;
  profile = state;
  ++revision;
  byId("result").hidden = true;
  const { status, country, locale, zone } = state;
  const ready = status === "ready";
  const [title, detail] = messages[status] || messages.error;
  document.body.className =
    ready || status === "proxy"
      ? "ready"
      : ["error", "mismatch", "unavailable", "badLogin"].includes(status)
        ? "warning"
        : "";
  byId("title").textContent = title;
  byId("detail").textContent = detail;
  byId("region").hidden = !ready;
  byId("country").textContent = ready ? new Intl.DisplayNames(["ru"], { type: "region" }).of(country) : "";
  byId("language").textContent = ready ? locale : "";
  byId("zone").textContent = ready ? zone : "";
  byId("retry").hidden = status !== "unlinked";
  byId("actions").hidden = !ready;
}
async function check(type = "status") {
  try {
    const [tab] = await chrome.tabs.query({ active: true, currentWindow: true });
    const url = /^https?:\/\//i.test(tab?.url || "") ? new URL(tab.url).origin : undefined;
    display(await chrome.runtime.sendMessage({ type, url }));
  } catch {
    display({ status: "error" });
  }
}
async function inspectTab() {
  if (profile?.status !== "ready") return;
  const version = ++revision;
  const result = byId("result");
  result.hidden = true;
  let ok = false,
    text;
  try {
    const [tab] = await chrome.tabs.query({ active: true, currentWindow: true });
    if (tab?.incognito || !/^https?:\/\//.test(tab?.url || "")) throw new Error("Restricted tab");
    const [{ result: matches }] = await chrome.scripting.executeScript({
      target: { tabId: tab.id },
      world: "MAIN",
      args: [profile.locale, profile.zone],
      func: (locale, zone) => {
        const canonical = new Intl.DateTimeFormat("en", { timeZone: zone }).resolvedOptions().timeZone;
        return [
          navigator.language === locale,
          new Intl.DateTimeFormat().resolvedOptions().timeZone === canonical,
        ];
      },
    });
    if (!Array.isArray(matches) || matches.length !== 2 || !matches.every((x) => typeof x === "boolean"))
      throw Error();
    ok = matches[0] && matches[1];
    const what = matches[0]
      ? "Часовой пояс отличается."
      : matches[1]
        ? "Язык отличается."
        : "Язык и часовой пояс отличаются.";
    text = ok
      ? "Язык и часовой пояс страницы совпадают с выбранным регионом."
      : what + " Обновите вкладку и проверьте снова.";
  } catch {
    text = "Нет доступа к странице. Откройте HTTP- или HTTPS-сайт и проверьте разрешения расширения.";
  }
  if (version !== revision) return;
  result.textContent = text;
  result.dataset.ok = String(ok);
  result.hidden = false;
}
byId("check").addEventListener("click", inspectTab);
byId("retry").addEventListener("click", () => check("retry"));
byId("refresh").addEventListener("click", async () => {
  try {
    await chrome.tabs.reload();
    window.close();
  } catch {
    byId("detail").textContent = "Обновите страницу вручную.";
  }
});
check();
setInterval(check, 1000);
