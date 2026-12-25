// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

"use strict";
const desktop = "../../desktop/docs/desktop.png";
const phases = [
  {
    scenario: "04",
    title: "Одна страна для двух сервисов",
    text: "В группе «Видео» меняем закрепление с Германии на Финляндию. Выбор действует сразу для YouTube и Twitch. Рабочий прокси остаётся прежним.",
    proof:
      "Редактор Android на эмуляторе. На первом снимке настройки до изменения, на втором — после одного сохранения.",
    layout: "pair",
    images: [
      ["germany.png", "Видео через Германию"],
      ["finland.png", "Видео через Финляндию"],
    ],
  },
  {
    scenario: "05",
    title: "У каждого направления свой выход",
    text: "На ПК для видео разрешены оба сервера. Проверяем три назначения одновременно. Видео использует VPN, рабочие запросы идут через прокси, банк — напрямую. В пакете осталось 7,6 ГБ.",
    proof:
      "Обзор Windows с вымышленными измерениями. Независимость передач проверена отдельно через локальные приёмники sing-box.",
    images: [[desktop, "Видео через Франкфурт, работа через прокси, банк напрямую"]],
  },
  {
    scenario: "08",
    title: "Первый сервер отключился",
    text: "У видео теперь Хельсинки. Открытая трансляция может прерваться, но новое соединение получает только разрешённый выход. У остальных групп адреса прежние.",
    proof:
      "WinForms с тестовыми событиями. На сетевом стенде проверен разрыв старого потока и повторное подключение.",
    images: [["backup.png", "Видео через резервный сервер в Хельсинки"]],
  },
  {
    scenario: "08",
    title: "Оба сервера недоступны",
    text: "Передача видео остановлена. Платный профиль не входит в эту группу. Его остаток не изменился. Банк и работа продолжают использовать свои выходы.",
    proof:
      "Тестовый отказ двух серверов. Запрещённый выбор платного профиля отклоняется также на уровне ядра.",
    images: [["stopped.png", "Частичная недоступность группы Видео"]],
  },
  {
    scenario: "08",
    title: "Chrome убирает прежний регион",
    text: "На отдельном примере сайта видно, какой маршрут выбран и почему. После остановки группы расширение перестаёт выдавать координаты и снимает регион страницы.",
    proof:
      "Chrome for Testing, локальный домен и тестовые сообщения Desktop. Проверены заголовки и параметры реальной вкладки.",
    layout: "browser",
    images: [
      ["../../desktop/extension/docs/desktop-route.png", "Регион включён для тестового сайта"],
      ["chrome-blocked.png", "Сайт остановлен, прежний регион удалён"],
    ],
  },
  {
    scenario: "08",
    title: "Связь восстановлена",
    text: "Франкфурт снова отвечает. Группа «Видео» доступна без правки правил и перезапуска всех направлений. Уже прерванный поток нужно открыть заново.",
    proof:
      "После восстановления форма вернулась к исходному состоянию. Сетевой тест подтвердил передачу через первый сервер.",
    images: [[desktop, "Возврат к исходным назначениям"]],
  },
  {
    scenario: "10",
    title: "Израсходовано 80% пакета",
    text: "Рабочие передачи достигли 8 ГБ из 10. Уведомление формируется один раз за период. Уровень расхода на устройстве может отличаться от расчёта поставщика.",
    proof:
      "Реальный счётчик с тестовыми приращениями. Проверены повторное открытие истории и отсутствие повторного сообщения.",
    images: [["warning.png", "Предупреждение при 8 ГБ"]],
  },
  {
    scenario: "10",
    title: "Рабочий выход приостановлен",
    text: "При достижении 10 ГБ закрываются текущие и новые соединения через платный профиль. Видео и банк остаются доступны. В новом периоде профиль будет проверен снова.",
    proof:
      "На стенде два соединения закрылись при малом тестовом лимите. Проверено восстановление в следующем расчётном месяце.",
    images: [["limit.png", "Остановлена только работа, лимит исчерпан"]],
  },
];
const byId = (id) => document.getElementById(id);
const tabs = [...document.querySelectorAll("nav button")];
let position = 0;
/** Показать выбранный шаг без сетевых обращений. */
function show(index) {
  position = Math.max(0, Math.min(phases.length - 1, index));
  const step = phases[position];
  byId("part").textContent =
    "Сценарий " + step.scenario + " · Шаг " + (position + 1) + " из " + phases.length;
  byId("title").textContent = step.title;
  byId("description").textContent = step.text;
  byId("source").textContent = step.proof;
  byId("back").disabled = position === 0;
  byId("next").textContent = position === phases.length - 1 ? "К началу" : "Далее →";
  for (const tab of tabs) {
    if (phases[Number(tab.dataset.step)].scenario === step.scenario) tab.setAttribute("aria-current", "step");
    else tab.removeAttribute("aria-current");
  }
  const screens = byId("screens");
  screens.dataset.layout = step.layout || "single";
  screens.replaceChildren(
    ...step.images.map(([source, description]) => {
      const image = new Image();
      image.src = source;
      image.alt = description;
      return image;
    }),
  );
}
tabs.forEach((tab) => (tab.onclick = () => show(Number(tab.dataset.step))));
byId("back").onclick = () => show(position - 1);
byId("next").onclick = () => show((position + 1) % phases.length);
document.addEventListener("keydown", (event) => {
  if (event.key === "ArrowRight") show(position + 1);
  if (event.key === "ArrowLeft") show(position - 1);
});
show(0);
