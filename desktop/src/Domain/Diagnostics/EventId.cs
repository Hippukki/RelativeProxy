// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Hippukki. Условия по разделу 7 GPL см. в NOTICE.txt.

namespace RelativeProxy
{
    /// <summary>
    /// Коды событий журнала и протокола сетевого процесса.
    /// </summary>
    /// <remarks>Числовые значения передаются между процессами и должны оставаться стабильными.</remarks>
    internal enum EventId
    {
        /// <summary>
        /// Клиент запущен.
        /// </summary>
        AppStart = 1,
        /// <summary>
        /// Клиент завершает работу.
        /// </summary>
        AppExit,
        /// <summary>
        /// Запущена проверка HTTP.
        /// </summary>
        TestHttp,
        /// <summary>
        /// Запущена проверка HTTPS.
        /// </summary>
        TestHttps,
        /// <summary>
        /// Прокси ответил на проверку.
        /// </summary>
        TestOk,
        /// <summary>
        /// Начато подключение по HTTP.
        /// </summary>
        StartHttp,
        /// <summary>
        /// Начато подключение по HTTPS.
        /// </summary>
        StartHttps,
        /// <summary>
        /// Пользователь запросил отключение.
        /// </summary>
        UserDisconnect,
        /// <summary>
        /// Пользователь отменил повышение прав.
        /// </summary>
        ElevationCancelled,
        /// <summary>
        /// Сетевой процесс установил связь.
        /// </summary>
        WorkerConnected,
        /// <summary>
        /// Получен адрес прокси.
        /// </summary>
        ProxyResolved,
        /// <summary>
        /// Конфигурация прошла проверку.
        /// </summary>
        ConfigChecked,
        /// <summary>
        /// Установлены фильтры WFP.
        /// </summary>
        WfpArmed,
        /// <summary>
        /// Прокси принял запрос.
        /// </summary>
        ProxyAccepted,
        /// <summary>
        /// Создан туннель.
        /// </summary>
        TunnelReady,
        /// <summary>
        /// Ожидается обновление маршрутов.
        /// </summary>
        RoutesPending,
        /// <summary>
        /// Не пройдена проверка DNS.
        /// </summary>
        DnsFailed,
        /// <summary>
        /// Не установлено соединение TCP.
        /// </summary>
        TcpFailed,
        /// <summary>
        /// Не пройдена проверка TLS.
        /// </summary>
        TlsFailed,
        /// <summary>
        /// Ошибка аутентификации TLS.
        /// </summary>
        TlsAuthFailed,
        /// <summary>
        /// Сбой проверки маршрута.
        /// </summary>
        RouteCheckFailed,
        /// <summary>
        /// Контрольная проверка пройдена.
        /// </summary>
        ProbeOk,
        /// <summary>
        /// Подключение подтверждено.
        /// </summary>
        Online,
        /// <summary>
        /// Проверка связи временно не проходит.
        /// </summary>
        Degraded,
        /// <summary>
        /// Прямой выход заблокирован.
        /// </summary>
        AccessBlocked,
        /// <summary>
        /// Защиту не удалось подтвердить.
        /// </summary>
        ProtectionUnverified,
        /// <summary>
        /// Туннель остановлен.
        /// </summary>
        Stopped,
        /// <summary>
        /// Требуется восстановление сети.
        /// </summary>
        RecoveryRequired,
        /// <summary>
        /// Запрошено восстановление сети.
        /// </summary>
        RestoreRequested,
        /// <summary>
        /// Сетевые фильтры сняты.
        /// </summary>
        RestoreOk,
        /// <summary>
        /// Пользователь отменил восстановление.
        /// </summary>
        RestoreCancelled,
        /// <summary>
        /// Восстановление завершилось ошибкой.
        /// </summary>
        RestoreFailed,
        /// <summary>
        /// Найдена ранее установленная блокировка.
        /// </summary>
        ExistingBlock,
        /// <summary>
        /// Параметры недоступны.
        /// </summary>
        SettingsUnavailable,
        /// <summary>
        /// Ошибка чтения данных входа.
        /// </summary>
        CredentialReadFailed,
        /// <summary>
        /// Ошибка сохранения данных входа.
        /// </summary>
        CredentialSaveFailed,
        /// <summary>
        /// Ошибка удаления данных входа.
        /// </summary>
        CredentialDeleteFailed,
        /// <summary>
        /// Ошибочные параметры профиля.
        /// </summary>
        InvalidProfile,
        /// <summary>
        /// Не удалось определить адрес прокси.
        /// </summary>
        ProxyResolutionFailed,
        /// <summary>
        /// Неверный формат ответа прокси.
        /// </summary>
        BadProxyResponse,
        /// <summary>
        /// Прокси отклонил запрос.
        /// </summary>
        ProxyRejected,
        /// <summary>
        /// Не удалось проверить TLS прокси.
        /// </summary>
        ProxyTlsFailed,
        /// <summary>
        /// Прокси не ответил.
        /// </summary>
        ProxyNoReply,
        /// <summary>
        /// Сетевой процесс не запущен.
        /// </summary>
        WorkerStartFailed,
        /// <summary>
        /// Сетевой процесс не вышел на связь.
        /// </summary>
        WorkerNotReady,
        /// <summary>
        /// Не подтверждён сетевой процесс.
        /// </summary>
        WorkerUnverified,
        /// <summary>
        /// Файл ядра отсутствует.
        /// </summary>
        EngineMissing,
        /// <summary>
        /// Контрольная сумма ядра не совпадает.
        /// </summary>
        EngineHashMismatch,
        /// <summary>
        /// Ошибка запуска ядра.
        /// </summary>
        EngineStartFailed,
        /// <summary>
        /// Ядро отклонило настройки.
        /// </summary>
        EngineConfigFailed,
        /// <summary>
        /// Ядро неожиданно завершилось.
        /// </summary>
        EngineExited,
        /// <summary>
        /// Не удалось остановить ядро.
        /// </summary>
        EngineStopFailed,
        /// <summary>
        /// Имя адаптера уже занято.
        /// </summary>
        AdapterBusy,
        /// <summary>
        /// Превышено время ожидания адаптера.
        /// </summary>
        AdapterTimedOut,
        /// <summary>
        /// Адаптер туннеля недоступен.
        /// </summary>
        AdapterLost,
        /// <summary>
        /// Ошибка операции WFP.
        /// </summary>
        WfpError,
        /// <summary>
        /// Фильтры WFP недоступны.
        /// </summary>
        WfpUnavailable,
        /// <summary>
        /// Конфликт идентификаторов фильтров.
        /// </summary>
        WfpConflict,
        /// <summary>
        /// Туннель уже используется.
        /// </summary>
        AlreadyRunning,
        /// <summary>
        /// Ошибка Windows.
        /// </summary>
        WindowsError,
        /// <summary>
        /// Ошибка ввода-вывода.
        /// </summary>
        IoError,
        /// <summary>
        /// Отказ в доступе.
        /// </summary>
        AccessDenied,
        /// <summary>
        /// Ошибка выполнения операции.
        /// </summary>
        OperationFailed,
        /// <summary>
        /// Истекло время проверки.
        /// </summary>
        CheckTimedOut,
        /// <summary>
        /// Ошибка установления соединения.
        /// </summary>
        ConnectionFailed,
        /// <summary>
        /// Сбой сетевого сеанса.
        /// </summary>
        SessionFailed,

        // Коды 67–69 зарезервированы за событиями прежнего журнала CONNECT.
        /// <summary>
        /// Весь трафик направляется через прокси.
        /// </summary>
        RoutesFull = 70,
        /// <summary>
        /// Прокси по умолчанию с прямыми исключениями.
        /// </summary>
        RoutesSplitProxy,
        /// <summary>
        /// Прямой маршрут по умолчанию с отдельными правилами прокси.
        /// </summary>
        RoutesSplitDirect,
        /// <summary>
        /// Запуск сеанса с управляемыми выходами.
        /// </summary>
        StartManaged,
        /// <summary>
        /// Попытка обновления подписки не удалась.
        /// </summary>
        SubscriptionFailed,
        /// <summary>
        /// Список серверов обновлён.
        /// </summary>
        SubscriptionUpdated,
        /// <summary>
        /// Достигнут заданный порог предупреждения.
        /// </summary>
        TrafficWarning,
        /// <summary>
        /// Платное подключение остановлено.
        /// </summary>
        TrafficStopped,
        /// <summary>
        /// Не удалось получить или сохранить статистику устройства.
        /// </summary>
        TrafficUnavailable,
        /// <summary>
        /// Локальные настройки не удалось подготовить для передачи сетевому процессу.
        /// </summary>
        WorkerSettingsInvalid
    }
}
