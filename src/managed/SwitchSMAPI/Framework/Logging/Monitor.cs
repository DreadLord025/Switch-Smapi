using System;
using System.Collections.Generic;

namespace SwitchSMAPI.Framework.Logging {

    /// <summary>Writes log messages for one source (a mod or SMAPI itself).</summary>
    public class Monitor : IMonitor {

        private readonly string          _source;
        private readonly LogManager      _manager;
        private readonly HashSet<string> _onceSeen = new HashSet<string>(StringComparer.Ordinal);
        private readonly object          _onceLock = new object();

        internal Monitor(string source, LogManager manager, bool verbose = false) {
            _source   = source ?? "(unknown)";
            _manager  = manager;
            IsVerbose = verbose;
        }

        public bool IsVerbose { get; }

        public void Log(string message, LogLevel level = LogLevel.Trace) {
            _manager.Write(_source, level, message);
        }

        public void LogOnce(string message, LogLevel level = LogLevel.Trace) {
            bool shouldLog;
            lock (_onceLock) {
                shouldLog = _onceSeen.Add(message ?? string.Empty);
            }
            if (shouldLog)
                Log(message!, level);
        }

        public void VerboseLog(string message) {
            if (IsVerbose) Log(message, LogLevel.Trace);
        }
    }
}
