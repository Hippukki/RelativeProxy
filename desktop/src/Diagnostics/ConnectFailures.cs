using System;
using System.Globalization;
using System.Threading;

namespace RelativeProxy
{
    /// <summary>
    /// Фильтр ошибок CONNECT с ограничением частоты сообщений.
    /// </summary>
    /// <remarks>Из вывода ядра сохраняет только категорию сбоя или код HTTP.</remarks>
    internal sealed class ConnectFailures
    {
        /// <summary>
        /// Признак сообщения о подключении через прокси.
        /// </summary>
        const string Marker = "using outbound/http[upstream]: ";

        /// <summary>
        /// Начало описания статуса HTTP.
        /// </summary>
        const string Status = "unexpected status: ";

        /// <summary>
        /// Внутренний код разрыва соединения.
        /// </summary>
        const int Closed = 1;

        /// <summary>
        /// Внутренний код превышения времени ожидания.
        /// </summary>
        const int TimedOut = 2;

        /// <summary>
        /// Первая ошибка, ожидающая обработки.
        /// </summary>
        int pending;

        /// <summary>
        /// Время следующей разрешённой отправки в миллисекундах.
        /// </summary>
        long next;

        /// <summary>
        /// Распознать отказ прокси в строке ядра.
        /// </summary>
        /// <param name="line">Строка стандартного вывода или потока ошибок.</param>
        public void Observe(string line)
        {
            if (string.IsNullOrEmpty(line))
                return;
            int pos = line.IndexOf(Marker, StringComparison.OrdinalIgnoreCase);
            if (pos < 0)
                return;
            var detail = line.Substring(pos + Marker.Length);
            int code;
            if (detail.StartsWith(Status, StringComparison.OrdinalIgnoreCase))
            {
                int start = Status.Length;
                if (detail.Length < start + 3 || (detail.Length > start + 3 && detail[start + 3] != ' ') ||
                    !int.TryParse(detail.Substring(start, 3), NumberStyles.None, CultureInfo.InvariantCulture, out code) ||
                    code < 300 || code > 599)
                    return;
            }
            else if (detail.EndsWith("timeout", StringComparison.OrdinalIgnoreCase) ||
                    detail.EndsWith("deadline exceeded", StringComparison.OrdinalIgnoreCase))
                code = TimedOut;
            else if (detail.EndsWith("EOF", StringComparison.OrdinalIgnoreCase) ||
                    detail.EndsWith("connection reset by peer", StringComparison.OrdinalIgnoreCase) ||
                    detail.IndexOf("forcibly closed by the remote host", StringComparison.OrdinalIgnoreCase) >= 0)
                code = Closed;
            else
                return;
            Interlocked.CompareExchange(ref pending, code, 0);
        }

        /// <summary>
        /// Забрать ожидающую ошибку с учётом интервала отправки.
        /// </summary>
        /// <param name="now">Время от начала наблюдения в миллисекундах.</param>
        /// <param name="data">Подготовленное событие при успехе.</param>
        /// <returns>Истина, если событие следует передать.</returns>
        public bool TryRead(long now, out Diagnostic data)
        {
            int code = Interlocked.Exchange(ref pending, 0);
            data = default(Diagnostic);
            if (code == 0 || now < next)
                return false;
            next = now + 5000;
            data = code == Closed ? new Diagnostic(EventId.ConnectClosed) :
                 code == TimedOut ? new Diagnostic(EventId.ConnectTimeout) :
                 new Diagnostic(EventId.ConnectRejected, code);
            return true;
        }
    }
}
