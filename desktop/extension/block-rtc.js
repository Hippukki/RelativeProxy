/** @file Ограничение WebRTC в контексте страницы при выборе строгого режима. */
// Выполняется в контексте самой страницы до её обычных скриптов.
// Здесь нет настроек прокси, обращений к документу, сети или хранилищу.
(() => {
  for (const key of ["RTCPeerConnection", "webkitRTCPeerConnection", "RTCIceGatherer", "RtcTransport"]) {
    if (!(key in globalThis)) continue;
    try {
      Object.defineProperty(globalThis, key, {
        value: undefined,
        configurable: false,
        writable: false,
      });
    } catch {
      // Свойство может быть защищено браузером или другим расширением.
    }
  }
})();
