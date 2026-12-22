// SE2Core, adapted for Hax. Only the engine process opens the active profile's log.
using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace SE2Core;

internal static class Log
{
    private static readonly ConcurrentQueue<string> Queue = new();
    private static readonly object WriterLock = new();
    private static StreamWriter? _writer;

    public static string Short { get; private set; } = "Plugin";
    public static string? Path { get; private set; }

    public static string Folder { get; private set; } = null!;
    public static void Init(string shortName) => Short = shortName;

    // The bootstrap process only queues startup messages and never creates a file.
    public static void Open(string appDataPath)
    {
        if (string.IsNullOrWhiteSpace(appDataPath)) throw new InvalidOperationException("Missing SE2 profile path");
        lock (WriterLock)
        {
            if (Folder != null) return;
            Folder = System.IO.Path.Combine(appDataPath, Short);
            try
            {
                Directory.CreateDirectory(Folder);
                Path = System.IO.Path.Combine(Folder, $"{Short}_{DateTime.Now:yyyyMMdd_HHmmss}_{Environment.ProcessId}.log");
                _writer = new StreamWriter(Path, append: true) { AutoFlush = true };
                // Keep this run and four previous logs. Never prune settings, reports or unrelated files.
                var pattern = new Regex($@"^{Regex.Escape(Short)}_[0-9]{{8}}_[0-9]{{6}}_[0-9]+\.log\z");
                var old = new DirectoryInfo(Folder).EnumerateFiles(Short + "_*.log")
                    .Where(f => f.FullName != Path && pattern.IsMatch(f.Name))
                    .OrderByDescending(f => f.LastWriteTimeUtc).ThenByDescending(f => f.Name).Skip(4);
                foreach (var file in old)
                    try { file.Delete(); } catch (IOException) { }
            }
            catch (Exception) { /* File logging is best effort, even on a read-only profile. */ }
        }
    }

    /// <summary>Queue a line. Prefixed with [Short] automatically.</summary>
    public static void Write(string message) => Queue.Enqueue($"{DateTime.Now:HH:mm:ss.fff} [{Short}] {message}");

    public static void Flush()
    {
        lock (WriterLock)
        {
            if (Folder == null) return;
            while (Queue.TryDequeue(out var line))
            {
                try { _writer?.WriteLine(line); }
                catch { }
            }
        }
    }

    public static void Close()
    {
        Flush();
        lock (WriterLock)
        {
            try { _writer?.Dispose(); } catch { }
            _writer = null;
        }
    }
}
