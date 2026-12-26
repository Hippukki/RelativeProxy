// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

/** @file Локальный просмотр примера без запросов к провайдерам и подключения к сети. */
"use strict";

/** Снимок при работе всех трёх направлений. */
const desktop = "../../desktop/docs/desktop.png";

/** Состояния клиентов со снимками и доступными описаниями. */
const screens = [
  {
    section: "country",
    title: "Одна страна для двух сервисов",
    text: "На телефоне меняем закрепление группы «Видео» с Германии на Финляндию. Выбор действует сразу для YouTube и Twitch.",
    tip: "Рабочий прокси остаётся прежним. Настройки компьютера и телефона независимы.",
    layout: "pair",
    images: [
      ["germany.png", "Видео через Германию"],
      ["finland.png", "Видео через Финляндию"],
    ],
  },
  {
    section: "routes",
    title: "У каждого направления свой выход",
    text: "В Windows для видео разрешены обе страны. Голубая дуга идёт из США к VPN во Франкфурте, янтарная — к рабочему прокси в Нидерландах. Банк подключается напрямую.",
    tip: "Откройте нужную группу, чтобы узнать внешний IP и время последнего ответа.",
    images: [[desktop, "Видео через VPN, работа через прокси, банк напрямую"]],
  },
  {
    section: "failover",
    title: "Первый сервер отключился",
    text: "Голубая дуга теперь ведёт в Хельсинки. Новые соединения группы «Видео» идут через разрешённый резерв. У остальных групп адреса прежние.",
    tip: "Переход может прервать трансляцию. Если плеер не возобновил передачу, откройте видео заново.",
    images: [["backup.png", "Видео через разрешённый сервер в Хельсинки"]],
  },
  {
    section: "failover",
    title: "Оба сервера недоступны",
    text: "Остановлена только группа «Видео». Платный профиль не входит в её список замен. В пакете по-прежнему 7,6 ГБ.",
    tip: "Проверьте доступность серверов, закрепление страны и срок подписки.",
    images: [["stopped.png", "Часть маршрутов недоступна"]],
  },
  {
    section: "failover",
    title: "Chrome снимает прежний регион",
    text: "В другой вкладке через VPN выбраны Нидерланды. После остановки группы расширение снимает регион страницы и перестаёт выдавать координаты выхода.",
    tip: "Окно расширения показывает прогноз по домену документа. У встроенного плеера может быть другой адрес.",
    layout: "browser",
    images: [
      ["../../desktop/extension/docs/desktop-route.png", "Подтверждённый регион сайта"],
      ["chrome-blocked.png", "Маршрут остановлен, прежний регион снят"],
    ],
  },
  {
    section: "failover",
    title: "Связь восстановлена",
    text: "Франкфурт снова отвечает. Новые соединения группы «Видео» получают разрешённый выход.",
    tip: "Не нужно править настройки каждого сервиса или перезапускать остальные направления.",
    images: [[desktop, "Восстановлены исходные назначения"]],
  },
  {
    section: "budget",
    title: "Израсходовано 80% пакета",
    text: "Рабочие передачи достигли 8 ГБ из 10. Уведомление появляется один раз за период.",
    tip: "Устройство и поставщик могут учитывать расход по-разному. При необходимости оставьте запас.",
    images: [["warning.png", "Предупреждение при 8 ГБ"]],
  },
  {
    section: "budget",
    title: "Рабочий выход приостановлен",
    text: "После достижения 10 ГБ закрываются текущие и новые соединения через платный профиль. Видео и банк остаются доступны.",
    tip: "В начале нового расчётного периода клиент снова проверит профиль.",
    images: [["limit.png", "Остановлена только работа, лимит исчерпан"]],
  },
];

/**
 * Получить элемент страницы.
 * @param {string} id Идентификатор элемента.
 * @returns {HTMLElement} Узел локальной страницы.
 */
const byId = (id) => document.getElementById(id);

/** Кнопки перехода к первому экрану каждого раздела. */
const tabs = [...document.querySelectorAll("nav button")];

/** Индекс открытого экрана. */
let position = 0;

/**
 * Добавить ссылку для просмотра снимка в исходном размере.
 * @param {string[]} item Путь и текстовая альтернатива.
 * @returns {HTMLAnchorElement} Ссылка с изображением.
 */
function picture([source, description]) {
  const link = document.createElement("a");
  link.href = source;
  link.target = "_blank";
  link.rel = "noopener noreferrer";
  const image = new Image();
  image.src = source;
  image.alt = description;
  link.append(image);
  return link;
}

/**
 * Перейти к выбранному экрану, сохраняя видимую отметку раздела.
 * @param {number} index Номер экрана с нуля.
 */
function show(index) {
  position = Math.max(0, Math.min(screens.length - 1, index));
  const step = screens[position];
  byId("part").textContent = "Шаг " + (position + 1) + " из " + screens.length;
  byId("title").textContent = step.title;
  byId("description").textContent = step.text;
  byId("tip").textContent = step.tip;
  byId("back").disabled = position === 0;
  byId("next").textContent = position === screens.length - 1 ? "К началу" : "Далее →";
  for (const tab of tabs) {
    if (screens[Number(tab.dataset.step)].section === step.section) tab.setAttribute("aria-current", "step");
    else tab.removeAttribute("aria-current");
  }
  const gallery = byId("screens");
  gallery.dataset.layout = step.layout || "single";
  gallery.replaceChildren(...step.images.map(picture));
}
tabs.forEach((tab) => (tab.onclick = () => show(Number(tab.dataset.step))));
byId("back").onclick = () => show(position - 1);
byId("next").onclick = () => show((position + 1) % screens.length);
document.addEventListener("keydown", (event) => {
  if (event.altKey || event.ctrlKey || event.metaKey) return;
  if (event.key === "ArrowRight") show(position + 1);
  if (event.key === "ArrowLeft") show(position - 1);
});
show(0);
