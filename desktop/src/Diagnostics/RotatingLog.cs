using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace RelativeProxy
{
    // One writer serializes rotation and exports. Callers on the UI and pipe threads never wait for disk.
    internal sealed class RotatingLog : IDisposable
    {
        static readonly Encoding Utf8 = new UTF8Encoding(false);
        readonly string directory, previous;
        public readonly string FilePath;
        readonly int limit;
        readonly BlockingCollection<Action> pending = new BlockingCollection<Action>(8192);
        readonly Thread writer;
        volatile bool failed;
        int disposed, dropped;

        public bool Failed => failed;

        public RotatingLog(string folder, int bytes)
        {
            directory = folder;
            limit = bytes;
            try
            {
                if (string.IsNullOrEmpty(directory) || !Path.IsPathRooted(directory) ||
                    directory.StartsWith(@"\\", StringComparison.Ordinal))
                    throw new IOException("Missing local journal directory");
                FilePath = Path.Combine(directory, "relative-proxy.log");
                previous = Path.Combine(directory, "relative-proxy.previous.log");
                writer = new Thread(WriteLoop) { Name = "Relative Proxy journal", IsBackground = true };
                writer.Start();
            }
            catch { failed = true; }
        }

        bool Enqueue(Action action)
        {
            if (writer == null || Volatile.Read(ref disposed) != 0)
                return false;
            try
            { return pending.TryAdd(action); }
            catch (InvalidOperationException) { return false; }
        }

        public void Append(string line)
        {
            if (!Enqueue(() => Write(line)))
            {
                failed = true;
                Interlocked.Increment(ref dropped);
            }
        }

        static void DenyLink(string path)
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Unexpected link");
        }

        void CheckDirectory()
        {
            Directory.CreateDirectory(directory);
            DenyLink(directory);
            var parent = Directory.GetParent(directory);
            if (parent != null)
                DenyLink(parent.FullName);
        }

        void WriteLoop()
        {
            foreach (var action in pending.GetConsumingEnumerable())
            {
                try
                { action(); }
                catch { failed = true; }
            }
        }

        void Write(string line)
        {
            CheckDirectory();
            int lost = Interlocked.Exchange(ref dropped, 0);
            var overflow = lost == 0 ? "" : DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss.fff'Z' ", CultureInfo.InvariantCulture)
                + "WARNING event=LogOverflow count=" + lost.ToString(CultureInfo.InvariantCulture) + "\r\n";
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

        // Capture both parts after queued records. Writing the user's export happens
        // separately so a slow removable drive cannot block incoming diagnostics.
        public async Task<string> ExportAsync(string destination)
        {
            var path = Path.GetFullPath(destination);
            if (string.Equals(path, FilePath, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(path, previous, StringComparison.OrdinalIgnoreCase))
                throw new IOException("Cannot overwrite the live journal");

            var snapshot = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
            if (!Enqueue(() =>
            {
                try
                {
                    CheckDirectory();
                    using (var output = new MemoryStream())
                    {
                        foreach (var part in new[] { previous, FilePath })
                        {
                            if (!File.Exists(part))
                                continue;
                            DenyLink(part);
                            using (var input = File.OpenRead(part))
                            {
                                if (input.Length > limit)
                                    throw new IOException("Unexpected journal size");
                                input.CopyTo(output);
                            }
                        }
                        if (output.Length == 0)
                            throw new IOException("No records");
                        snapshot.SetResult(output.ToArray());
                    }
                }
                catch (Exception ex) { snapshot.SetException(ex); }
            }))
                throw new IOException("Journal unavailable");

            var bytes = await snapshot.Task.ConfigureAwait(false);
            using (var export = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 4096, true))
                await export.WriteAsync(bytes, 0, bytes.Length).ConfigureAwait(false);
            return path;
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
