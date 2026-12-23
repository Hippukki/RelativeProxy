namespace RelativeProxy
{
    /// <summary>
    /// Результат проверки туннеля.
    /// </summary>
    internal enum RouteResult
    {
        /// <summary>
        /// Маршруты и контрольные службы готовы.
        /// </summary>
        Ready,
        /// <summary>
        /// Маршруты ещё не ведут через туннель.
        /// </summary>
        WaitingForRoutes,
        /// <summary>
        /// Не получен корректный ответ DNS.
        /// </summary>
        Dns,
        /// <summary>
        /// Не удалось установить TCP-соединение.
        /// </summary>
        Tcp,
        /// <summary>
        /// Не подтверждена работа TLS.
        /// </summary>
        Tls,
        /// <summary>
        /// Сертификат или согласование TLS отклонены.
        /// </summary>
        TlsHandshake,
        /// <summary>
        /// Локальная ошибка проверки.
        /// </summary>
        LocalError
    }
}
