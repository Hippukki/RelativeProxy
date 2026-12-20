using System;
using System.ComponentModel;
using System.Globalization;
using System.IO;

namespace RelativeProxy
{
    internal enum EventId
    {
        AppStart = 1, AppExit, TestHttp, TestHttps, TestOk, StartHttp, StartHttps, UserDisconnect,
        ElevationCancelled, WorkerConnected, ProxyResolved, ConfigChecked, WfpArmed, ProxyAccepted,
        TunnelReady, RoutesPending, DnsFailed, TcpFailed, TlsFailed, TlsAuthFailed, RouteCheckFailed,
        ProbeOk, Online, Degraded, AccessBlocked, ProtectionUnverified, Stopped, RecoveryRequired,
        RestoreRequested, RestoreOk, RestoreCancelled, RestoreFailed, ExistingBlock, SettingsUnavailable,
        CredentialReadFailed, CredentialSaveFailed, CredentialDeleteFailed,
        InvalidProfile, ProxyResolutionFailed, BadProxyResponse, ProxyRejected, ProxyTlsFailed, ProxyNoReply,
        WorkerStartFailed, WorkerNotReady, WorkerUnverified, EngineMissing, EngineHashMismatch,
        EngineStartFailed, EngineConfigFailed, EngineExited, EngineStopFailed, AdapterBusy, AdapterTimedOut,
        AdapterLost, WfpError, WfpUnavailable, WfpConflict, AlreadyRunning, WindowsError, IoError,
        AccessDenied, OperationFailed, CheckTimedOut, ConnectionFailed, SessionFailed,
        // IDs 67–69 belonged to the old sampled stream.
        RoutesFull = 70, RoutesSplitProxy, RoutesSplitDirect
    }

    internal struct Diagnostic
    {
        public readonly EventId Id;
        public readonly long Number;
        public readonly long ElapsedMs;
        public readonly long NextMs;
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        public Diagnostic(EventId id, long number = 0, long elapsedMs = -1, long nextMs = -1)
        {
            Id = id;
            Number = number;
            ElapsedMs = elapsedMs;
            NextMs = nextMs;
        }
        public string Encode()
        {
            return string.Format(Inv, "{0},{1},{2},{3}", (int)Id, Number, ElapsedMs, NextMs);
        }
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
        public static Diagnostic Routing(TrafficPlan plan)
        {
            var mode = !plan.Split ? EventId.RoutesFull :
                plan.DefaultProxy ? EventId.RoutesSplitProxy : EventId.RoutesSplitDirect;
            return new Diagnostic(mode, plan.Items.Count);
        }

        public string Level
        {
            get
            {
                switch (Id)
                {
                    case EventId.AppStart:
                    case EventId.AppExit:
                    case EventId.TestHttp:
                    case EventId.TestHttps:
                    case EventId.TestOk:
                    case EventId.StartHttp:
                    case EventId.StartHttps:
                    case EventId.UserDisconnect:
                    case EventId.ElevationCancelled:
                    case EventId.WorkerConnected:
                    case EventId.ProxyResolved:
                    case EventId.ConfigChecked:
                    case EventId.WfpArmed:
                    case EventId.ProxyAccepted:
                    case EventId.TunnelReady:
                    case EventId.ProbeOk:
                    case EventId.Online:
                    case EventId.Stopped:
                    case EventId.RestoreRequested:
                    case EventId.RestoreOk:
                    case EventId.RestoreCancelled:
                    case EventId.RoutesFull:
                    case EventId.RoutesSplitDirect:
                    case EventId.RoutesSplitProxy:
                        return "INFO";
                    case EventId.RoutesPending:
                    case EventId.Degraded:
                    case EventId.ExistingBlock:
                    case EventId.InvalidProfile:
                    case EventId.AlreadyRunning:
                    case EventId.SettingsUnavailable:
                        return "WARNING";
                    default:
                        return "ERROR";
                }
            }
        }

        public string Format(DateTime utc)
        {
            var line = utc.ToString("yyyy-MM-dd HH:mm:ss.fff'Z' ", Inv) + Level + " event=" + Id;
            if (Id == EventId.RoutesFull || Id == EventId.RoutesSplitProxy || Id == EventId.RoutesSplitDirect)
                return line + " rules=" + Number.ToString(Inv);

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
