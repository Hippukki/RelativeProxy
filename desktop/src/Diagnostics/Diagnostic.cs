using System;
using System.ComponentModel;
using System.Globalization;
using System.IO;

namespace RelativeProxy
{
    /// <summary>
    /// Структурированное событие сетевого сеанса.
    /// </summary>
    internal struct Diagnostic
    {
        /// <summary>
        /// Вид события.
        /// </summary>
        public readonly EventId Id;

        /// <summary>
        /// Числовой код или ноль при его отсутствии.
        /// </summary>
        public readonly long Number;

        /// <summary>
        /// Длительность операции в миллисекундах или −1.
        /// </summary>
        public readonly long ElapsedMs;

        /// <summary>
        /// Задержка до следующей проверки в миллисекундах или −1.
        /// </summary>
        public readonly long NextMs;

        /// <summary>
        /// Формат чисел протокола независимо от языка Windows.
        /// </summary>
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>
        /// Сформировать событие журнала.
        /// </summary>
        /// <param name="id">Вид события.</param>
        /// <param name="number">Числовой код.</param>
        /// <param name="elapsedMs">Длительность в миллисекундах.</param>
        /// <param name="nextMs">Интервал до следующей проверки в миллисекундах.</param>
        public Diagnostic(EventId id, long number = 0, long elapsedMs = -1, long nextMs = -1)
        {
            Id = id;
            Number = number;
            ElapsedMs = elapsedMs;
            NextMs = nextMs;
        }

        /// <summary>
        /// Записать событие в формате канала.
        /// </summary>
        /// <returns>Четыре числовых поля через запятую.</returns>
        public string Encode()
        {
            return string.Format(Inv, "{0},{1},{2},{3}", (int)Id, Number, ElapsedMs, NextMs);
        }

        /// <summary>
        /// Проверить числовые поля сообщения.
        /// </summary>
        /// <param name="raw">Строка сетевого процесса.</param>
        /// <param name="data">Распознанное событие при успехе.</param>
        /// <returns>Истина при известном коде и допустимых значениях.</returns>
        public static bool TryDecode(string raw, out Diagnostic data)
        {
            data = default(Diagnostic);
            if (string.IsNullOrEmpty(raw) || raw.Length > 80)
                return false;
            var parts = raw.Split(',');
            int id;
            long code, elapsed, next;
            const NumberStyles numeric = NumberStyles.AllowLeadingSign;
            if (parts.Length != 4 || !int.TryParse(parts[0], NumberStyles.None, Inv, out id) || !Enum.IsDefined(typeof(EventId), id)
                || !long.TryParse(parts[1], numeric, Inv, out code) || code < int.MinValue || code > uint.MaxValue
                || !long.TryParse(parts[2], numeric, Inv, out elapsed) || elapsed < -1 || elapsed > int.MaxValue
                || !long.TryParse(parts[3], numeric, Inv, out next) || next < -1 || next > 60000)
                return false;
            data = new Diagnostic((EventId)id, code, elapsed, next);
            return true;
        }

        /// <summary>
        /// Выбрать безопасный код для исключения.
        /// </summary>
        /// <param name="ex">Перехваченное исключение.</param>
        /// <returns>Событие без исходного текста исключения.</returns>
        public static Diagnostic FromException(Exception ex)
        {
            if (ex is DisplayError known)
                return known.Diagnostic;
            if (ex is AggregateException)
                ex = ex.GetBaseException();
            if (ex is Win32Exception w)
                return new Diagnostic(EventId.WindowsError, w.NativeErrorCode);
            if (ex is UnauthorizedAccessException)
                return new Diagnostic(EventId.AccessDenied);
            if (ex is IOException)
                return new Diagnostic(EventId.IoError, ex.HResult);
            if (ex is TimeoutException)
                return new Diagnostic(EventId.CheckTimedOut);
            return new Diagnostic(EventId.OperationFailed);
        }

        /// <summary>
        /// Сформировать событие проверки маршрута.
        /// </summary>
        /// <param name="result">Результат проверки.</param>
        /// <param name="duration">Затраченное время в миллисекундах.</param>
        /// <param name="next">Задержка до следующей попытки в миллисекундах.</param>
        /// <returns>Событие с кодом этапа и длительностью.</returns>
        public static Diagnostic Probe(RouteResult result, long duration, long next)
        {
            EventId id;
            switch (result)
            {
                case RouteResult.Ready:
                    id = EventId.ProbeOk;
                    break;
                case RouteResult.WaitingForRoutes:
                    id = EventId.RoutesPending;
                    break;
                case RouteResult.Dns:
                    id = EventId.DnsFailed;
                    break;
                case RouteResult.Tcp:
                    id = EventId.TcpFailed;
                    break;
                case RouteResult.Tls:
                    id = EventId.TlsFailed;
                    break;
                case RouteResult.TlsHandshake:
                    id = EventId.TlsAuthFailed;
                    break;
                default:
                    id = EventId.RouteCheckFailed;
                    break;
            }
            return new Diagnostic(id, 0, Math.Max(0, duration), next);
        }

        /// <summary>
        /// Подготовить строку локального журнала.
        /// </summary>
        /// <param name="utc">Время события в UTC.</param>
        /// <returns>Метка времени, вид события и доступные числовые поля.</returns>
        public string Format(DateTime utc)
        {
            var line = utc.ToString("yyyy-MM-dd HH:mm:ss.fff'Z' ", Inv) + Id.ToString();
            if (Number != 0)
            {
                line += Id == EventId.WfpError ? " code=0x" + Number.ToString("X8", Inv) : " code=" + Number.ToString(Inv);
            }
            if (ElapsedMs >= 0)
                line += " ms=" + ElapsedMs.ToString(Inv);
            if (NextMs >= 0)
                line += " next_ms=" + NextMs.ToString(Inv);
            return line;
        }
    }
}
