using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace RelativeProxy
{
    // Compact journal only. NetworkTrace produces a separate, local diagnostic stream.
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
        ConnectRejected, ConnectClosed, ConnectTimeout,
        RoutesFull, RoutesSplitProxy, RoutesSplitDirect,
        ConnectRejectedName, ConnectRejectedIPv4, ConnectRejectedIPv6
    }

    // Never queue a raw engine message. Even its target is reduced to an address family.
    internal sealed class ConnectFailures
    {
        const string Marker = "using outbound/http[upstream]: ";
        const string Status = "unexpected status: ";
        readonly object sync = new object();
        Diagnostic? pending;
        long next;

        static EventId RejectionKind(string line, int marker)
        {
            const string prefix = "open connection to ";
            int start = line.IndexOf(prefix, StringComparison.OrdinalIgnoreCase);
            if (start < 0 || start + prefix.Length >= marker)
                return EventId.ConnectRejected;

            start += prefix.Length;
            int length = marker - start;
            if (length > 270)
                return EventId.ConnectRejected;

            string target = line.Substring(start, length).TrimEnd();
            int colon = target.LastIndexOf(':');
            if (colon < 1 || !ushort.TryParse(target.Substring(colon + 1), out _))
                return EventId.ConnectRejected;

            string host = target.Substring(0, colon).Trim('[', ']');
            if (IPAddress.TryParse(host, out var address))
                return address.AddressFamily == AddressFamily.InterNetwork
                    ? EventId.ConnectRejectedIPv4 : EventId.ConnectRejectedIPv6;
            return Uri.CheckHostName(host) == UriHostNameType.Dns
                ? EventId.ConnectRejectedName : EventId.ConnectRejected;
        }

        public void Observe(string line)
        {
            if (string.IsNullOrEmpty(line))
                return;
            int pos = line.IndexOf(Marker, StringComparison.OrdinalIgnoreCase);
            if (pos < 0)
                return;
            var detail = line.Substring(pos + Marker.Length);
            Diagnostic failure;
            if (detail.StartsWith(Status, StringComparison.OrdinalIgnoreCase))
            {
                int start = Status.Length;
                if (detail.Length < start + 3 || (detail.Length > start + 3 && detail[start + 3] != ' ') ||
                    !int.TryParse(detail.Substring(start, 3), NumberStyles.None, CultureInfo.InvariantCulture, out int code) ||
                    code < 300 || code > 599)
                    return;
                failure = new Diagnostic(RejectionKind(line, pos), code);
            }
            else if (detail.EndsWith("timeout", StringComparison.OrdinalIgnoreCase) ||
                    detail.EndsWith("deadline exceeded", StringComparison.OrdinalIgnoreCase))
                failure = new Diagnostic(EventId.ConnectTimeout);
            else if (detail.EndsWith("EOF", StringComparison.OrdinalIgnoreCase) ||
                    detail.EndsWith("connection reset by peer", StringComparison.OrdinalIgnoreCase) ||
                    detail.IndexOf("forcibly closed by the remote host", StringComparison.OrdinalIgnoreCase) >= 0)
                failure = new Diagnostic(EventId.ConnectClosed);
            else
                return;
            lock (sync)
            {
                if (!pending.HasValue)
                    pending = failure;
            }
        }

        public bool TryRead(long now, out Diagnostic data)
        {
            lock (sync)
            {
                var failure = pending;
                pending = null;
                data = default(Diagnostic);
                if (!failure.HasValue || now < next)
                    return false;

                next = now + 5000;
                data = failure.Value;
                return true;
            }
        }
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

        public string Format(DateTime utc)
        {
            var line = utc.ToString("yyyy-MM-dd HH:mm:ss.fff'Z' ", Inv);
            if (Id == EventId.RoutesFull || Id == EventId.RoutesSplitProxy || Id == EventId.RoutesSplitDirect)
                return line + Id + " rules=" + Number.ToString(Inv);

            string target = Id == EventId.ConnectRejectedName ? "name" :
                Id == EventId.ConnectRejectedIPv4 ? "ipv4" :
                Id == EventId.ConnectRejectedIPv6 ? "ipv6" : null;
            line += target == null ? Id.ToString() : nameof(EventId.ConnectRejected);
            if (Number != 0)
            {
                line += Id == EventId.WfpError ? " code=0x" + Number.ToString("X8", Inv) : " code=" + Number.ToString(Inv);
            }
            if (target != null)
                line += " target=" + target;
            if (ElapsedMs >= 0)
                line += " ms=" + ElapsedMs.ToString(Inv);
            if (NextMs >= 0)
                line += " next_ms=" + NextMs.ToString(Inv);
            return line;
        }
    }

    // Only the desktop UI owns a journal. The elevated worker sends typed events over its existing pipe.
    internal sealed class Journal : IDisposable
    {
        public const int LimitBytes = 256 * 1024;
        const int DisplayCount = 100;
        const int NetworkLimitBytes = 4 * 1024 * 1024;
        readonly Queue<string> recent = new Queue<string>();
        readonly RotatingLog summary;
        readonly RotatingLog network;
        int disposed;

        public string FilePath => summary.FilePath;
        public string NetworkFilePath => network.FilePath;
        public bool Failed => summary.Failed || network.Failed;
        public bool HasGatewayFailure { get; private set; }

        public static string DefaultDirectory()
        {
            try
            {
                var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                return string.IsNullOrEmpty(root) ? null : Path.Combine(root, "RelativeProxy", "Logs");
            }
            catch { return null; }
        }
        public Journal(string folder, int bytes = LimitBytes, int networkBytes = NetworkLimitBytes)
        {
            summary = new RotatingLog(folder, "relative-proxy", bytes, 256);
            network = new RotatingLog(folder, "relative-proxy-network", networkBytes, 8192);
        }

        public void AddNetwork(string record)
        {
            if (Volatile.Read(ref disposed) == 0 && NetworkTrace.IsRecord(record))
                network.Append(record);
        }

        public void Add(EventId id)
        {
            Add(new Diagnostic(id));
        }
        public void Error(Exception ex)
        {
            Add(Diagnostic.FromException(ex));
        }
        public void Add(Diagnostic item)
        {
            if (Volatile.Read(ref disposed) != 0 || !Enum.IsDefined(typeof(EventId), item.Id))
                return;
            var line = item.Format(DateTime.UtcNow);
            if (item.Id == EventId.AppStart)
                line += " app=" + typeof(Journal).Assembly.GetName().Version.ToString(3) + " engine=1.14.10";
            lock (recent)
            {
                if (item.Id == EventId.StartHttp || item.Id == EventId.StartHttps)
                    HasGatewayFailure = false;
                if (item.Number == 502 && (item.Id == EventId.ConnectRejected ||
                    item.Id == EventId.ConnectRejectedName || item.Id == EventId.ConnectRejectedIPv4 ||
                    item.Id == EventId.ConnectRejectedIPv6))
                    HasGatewayFailure = true;

                if (recent.Count >= DisplayCount)
                    recent.Dequeue();
                recent.Enqueue(line);
            }
            summary.Append(line);
            // These throttled entries are already present in the detailed stream.
            if (item.Id != EventId.ConnectRejected && item.Id != EventId.ConnectRejectedName &&
                item.Id != EventId.ConnectRejectedIPv4 && item.Id != EventId.ConnectRejectedIPv6 &&
                item.Id != EventId.ConnectClosed && item.Id != EventId.ConnectTimeout)
                network.Append(line);
        }

        public string Snapshot()
        {
            lock (recent)
                return string.Join("\r\n", recent.ToArray());
        }
        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0)
                return;
            summary.Dispose();
            network.Dispose();
        }
    }

    internal sealed class RotatingLog : IDisposable
    {
        static readonly Encoding Utf8 = new UTF8Encoding(false);
        readonly string directory;
        public readonly string FilePath;
        readonly string previous;
        readonly int limit;
        readonly BlockingCollection<string> pending;
        readonly Thread writer;
        volatile bool failed;
        int disposed, dropped;

        public bool Failed => failed;

        public RotatingLog(string folder, string name, int bytes, int capacity)
        {
            directory = folder;
            limit = bytes;
            pending = new BlockingCollection<string>(capacity);
            try
            {
                if (string.IsNullOrEmpty(directory) || !Path.IsPathRooted(directory))
                {
                    failed = true;
                    return;
                }
                FilePath = Path.Combine(directory, name + ".log");
                previous = Path.Combine(directory, name + ".previous.log");
                writer = new Thread(WriteLoop) { Name = name, IsBackground = true };
                writer.Start();
            }
            catch { failed = true; }
        }

        public void Append(string line)
        {
            if (writer == null || Volatile.Read(ref disposed) != 0)
                return;
            try
            {
                if (!pending.TryAdd(line))
                {
                    failed = true;
                    Interlocked.Increment(ref dropped);
                }
            }
            catch (InvalidOperationException) { failed = true; }
        }

        static void DenyLink(string path)
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Unexpected link");
        }
        void WriteLoop()
        {
            foreach (var line in pending.GetConsumingEnumerable())
            {
                try
                {
                    if (directory.StartsWith(@"\\", StringComparison.Ordinal))
                        throw new IOException("Local folder required");
                    Directory.CreateDirectory(directory);
                    DenyLink(directory);
                    var parent = Directory.GetParent(directory);
                    if (parent != null)
                        DenyLink(parent.FullName);
                    int lost = Interlocked.Exchange(ref dropped, 0);
                    var overflow = lost == 0 ? "" : DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss.fff'Z' ", CultureInfo.InvariantCulture)
                        + "LogOverflow count=" + lost.ToString(CultureInfo.InvariantCulture) + "\r\n";
                    var bytes = Utf8.GetBytes(overflow + line + "\r\n");
                    if (File.Exists(FilePath))
                    {
                        DenyLink(FilePath);
                        if (new FileInfo(FilePath).Length + bytes.Length > limit)
                        {
                            if (File.Exists(previous))
                            {
                                DenyLink(previous);
                                File.Delete(previous);
                            }
                            File.Move(FilePath, previous);
                        }
                    }
                    using (var file = new FileStream(FilePath, FileMode.Append, FileAccess.Write, FileShare.Read))
                        file.Write(bytes, 0, bytes.Length);
                }
                catch { failed = true; } // A disk problem must never affect network protection or recovery.
            }
        }
        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0)
                return;
            pending.CompleteAdding();
            if (writer == null || !writer.IsAlive || writer.Join(1500))
                pending.Dispose();
        }
    }
}
