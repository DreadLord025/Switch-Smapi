using System;
using System.IO;
using System.Text;

namespace SwitchSMAPI.Framework.Logging {

    /// <summary>
    /// Owns the log file and hands out <see cref="Monitor"/> instances.
    /// All writes go through here and are serialised with a lock. Writes are
    /// buffered (flushed immediately for warnings/errors) and the log rotates
    /// once it exceeds <see cref="MAX_FILE_BYTES"/>.
    /// </summary>
    public class LogManager : IDisposable {

        private const string LATEST_FILE   = "SMAPI-latest.log";
        private const string PREVIOUS_FILE = "SMAPI-previous.log";
        private const long   MAX_FILE_BYTES = 10L * 1024 * 1024; // 10 MB
        private const int    FLUSH_EVERY_LINES = 16;

        private readonly string       _logDir;
        private readonly string       _latestPath;
        private readonly string       _previousPath;
        private          StreamWriter? _writer;
        private readonly object       _lock = new object();
        private          bool         _disposed;
        private          long         _bytesWritten;
        private          int          _linesSinceFlush;

        private static readonly string[] LevelLabels = {
            "TRACE", "DEBUG", "INFO ", "WARN ", "ERROR", "ALERT"
        };

        public LogManager(string logDirectory) {
            _logDir = logDirectory;
            _latestPath = Path.Combine(logDirectory, LATEST_FILE);
            _previousPath = Path.Combine(logDirectory, PREVIOUS_FILE);
            Directory.CreateDirectory(logDirectory);

            // Rotate previous log
            try {
                if (File.Exists(_latestPath))
                    File.Copy(_latestPath, _previousPath, overwrite: true);
            } catch { /* rotation is best-effort */ }

            _writer = OpenWriter();
            WriteHeader();
        }

        public Monitor GetMonitor(string source, bool verbose = false) {
            return new Monitor(source, this, verbose);
        }

        internal void Write(string source, LogLevel level, string message) {
            if (_disposed) return;

            int levelIndex = Math.Max(0, Math.Min((int)level, LevelLabels.Length - 1));
            string label = LevelLabels[levelIndex];
            string line = "[" + DateTime.Now.ToString("HH:mm:ss") + "][" + label + "][" + (source ?? "(unknown)") + "] " + message;

            lock (_lock) {
                if (_writer == null) return;

                if (_bytesWritten + line.Length + 2 > MAX_FILE_BYTES)
                    RotateLocked();

                _writer.WriteLine(line);
                _bytesWritten += line.Length + Environment.NewLine.Length;
                ++_linesSinceFlush;

                if (level >= LogLevel.Warn || _linesSinceFlush >= FLUSH_EVERY_LINES) {
                    _writer.Flush();
                    _linesSinceFlush = 0;
                }
            }

            if (level >= LogLevel.Warn) {
                try { Console.Error.WriteLine(line); } catch { /* no console */ }
            }
        }

        public void Dispose() {
            if (_disposed) return;
            _disposed = true;

            lock (_lock) {
                try {
                    if (_writer != null) {
                        _writer.WriteLine("[" + DateTime.Now.ToString("HH:mm:ss") + "][INFO ][LogManager] Log closed.");
                        _writer.Flush();
                        _writer.Dispose();
                    }
                } catch { /* best-effort */ }
                _writer = null;
            }
        }

        private StreamWriter OpenWriter() {
            var stream = new FileStream(_latestPath, FileMode.Create, FileAccess.Write, FileShare.Read, 8192);
            return new StreamWriter(stream, Encoding.UTF8, bufferSize: 8192);
        }

        private void RotateLocked() {
            try {
                _writer?.Flush();
                _writer?.Dispose();
            } catch { }
            try {
                if (File.Exists(_latestPath))
                    File.Copy(_latestPath, _previousPath, overwrite: true);
            } catch { }
            _writer = OpenWriter();
            _bytesWritten = 0;
            _linesSinceFlush = 0;
            WriteHeaderLocked();
        }

        private void WriteHeader() {
            lock (_lock) { WriteHeaderLocked(); }
        }

        private void WriteHeaderLocked() {
            if (_writer == null) return;
            string sep = new string('=', 60);
            string block = sep + Environment.NewLine
                + "  Switch-SMAPI — Stardew Valley Mod Loader" + Environment.NewLine
                + "  Session started: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + Environment.NewLine
                + sep + Environment.NewLine;
            _writer.WriteLine(block);
            _writer.Flush();
            _bytesWritten += block.Length;
        }
    }
}
