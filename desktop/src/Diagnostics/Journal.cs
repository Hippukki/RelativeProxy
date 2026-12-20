using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace RelativeProxy
{
    // One writer in the unelevated desktop process, shared by local and worker events.
    internal sealed class Journal : IDisposable
    {
        public const int LimitBytes = 4 * 1024 * 1024;
        const int DisplayCount = 300;
        readonly Queue<string> recent = new Queue<string>();
        readonly RotatingLog file;
        string session = NewSession();
        int passed, failed;
        bool disposed;

        public string FilePath => file.FilePath;
        public bool Failed => file.Failed;

        static string NewSession() => Guid.NewGuid().ToString("N").Substring(0, 12);

        public static string DefaultDirectory()
        {
            try
            {
                var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                return string.IsNullOrEmpty(root) ? null : Path.Combine(root, "RelativeProxy", "Logs");
            }
            catch { return null; }
        }

        public Journal(string folder, int bytes = LimitBytes)
        {
            file = new RotatingLog(folder, bytes);
        }

        public void AddNetwork(string record)
        {
            if (NetworkTrace.IsRecord(record))
            {
                lock (recent)
                    Append(record);
            }
        }

        public void Begin(Profile profile, TrafficPlan plan)
        {
            Add(profile.Scheme == "https" ? EventId.StartHttps : EventId.StartHttp);
            var domains = plan.Items.Count(rule => !rule.App);
            var apps = plan.Items.Count - domains;
            var routing = Diagnostic.Routing(plan).Format(DateTime.UtcNow);
            lock (recent)
                Append(routing + " domains=" + domains + " apps=" + apps + " port=" + profile.Port);
        }

        public void Add(EventId id) => Add(new Diagnostic(id));

        public void Error(Exception ex) => Add(Diagnostic.FromException(ex));

        public void Add(Diagnostic item)
        {
            if (!Enum.IsDefined(typeof(EventId), item.Id))
                return;
            lock (recent)
            {
                bool connecting = item.Id == EventId.StartHttp || item.Id == EventId.StartHttps;
                if (connecting)
                {
                    session = NewSession();
                    passed = failed = 0;
                }

                var line = item.Format(DateTime.UtcNow);
                if (connecting || item.Id == EventId.AppStart)
                    line += " platform=windows os=" + Environment.OSVersion.Version +
                        " version=" + typeof(Journal).Assembly.GetName().Version.ToString(3) + " engine=1.14.10";

                if (item.NextMs >= 0)
                {
                    if (item.Id == EventId.ProbeOk)
                        passed++;
                    else if (item.Id != EventId.RoutesPending)
                        failed++;
                    line += string.Format(CultureInfo.InvariantCulture, " probesOk={0} probesFailed={1}", passed, failed);
                }
                Append(line);
            }
        }

        void Append(string record)
        {
            if (disposed)
                return;
            string line = record + " session=" + session;
            if (recent.Count >= DisplayCount)
                recent.Dequeue();
            recent.Enqueue(line);
            file.Append(line);
        }

        public string[] Entries()
        {
            lock (recent)
                return recent.ToArray();
        }

        public Task<string> ExportAsync(string destination) => file.ExportAsync(destination);

        public void Dispose()
        {
            lock (recent)
                disposed = true;
            file.Dispose();
        }
    }
}
