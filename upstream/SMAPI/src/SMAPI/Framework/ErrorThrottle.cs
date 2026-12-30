using System;
using System.Collections.Generic;

namespace StardewModdingAPI.Framework;

/// <summary>Throttles repeated identical error log messages per key over a rolling time window, with a bounded key map.</summary>
internal class ErrorThrottle
{
    /*********
    ** Fields
    *********/
    /// <summary>The maximum number of distinct keys tracked before the oldest is evicted.</summary>
    private const int MaxKeys = 64;

    /// <summary>The synchronization lock for <see cref="State"/>.</summary>
    private readonly object Sync = new();

    /// <summary>The tracked keys: last-log timestamp and suppressed repeat count.</summary>
    private readonly Dictionary<string, Entry> State = new();

    /// <summary>The minimum interval between repeated log entries for the same key.</summary>
    private readonly long WindowMs;


    /*********
    ** Public methods
    *********/
    /// <summary>Construct an instance.</summary>
    /// <param name="windowMs">The minimum interval between repeated log entries for the same key.</param>
    public ErrorThrottle(long windowMs = 10_000)
    {
        this.WindowMs = windowMs;
    }

    /// <summary>Get whether a message with the given key should be logged now, and how many identical repeats were suppressed since the last log.</summary>
    /// <param name="key">The message key (for example exception type + message).</param>
    /// <param name="suppressed">The number of identical repeats suppressed since the key was last logged.</param>
    /// <returns>Returns <c>true</c> if the message should be logged/written now; else <c>false</c>.</returns>
    public bool ShouldLog(string key, out int suppressed)
    {
        suppressed = 0;
        long now = Environment.TickCount64;
        lock (this.Sync)
        {
            if (this.State.TryGetValue(key, out Entry? entry))
            {
                if (now - entry.LastLoggedAt < this.WindowMs)
                {
                    entry.Suppressed++;
                    return false;
                }

                suppressed = entry.Suppressed;
                entry.Suppressed = 0;
                entry.LastLoggedAt = now;
                return true;
            }

            if (this.State.Count >= MaxKeys)
            {
                string? oldestKey = null;
                long oldest = long.MaxValue;
                foreach (KeyValuePair<string, Entry> pair in this.State)
                {
                    if (pair.Value.LastLoggedAt < oldest)
                    {
                        oldest = pair.Value.LastLoggedAt;
                        oldestKey = pair.Key;
                    }
                }

                if (oldestKey is not null)
                    this.State.Remove(oldestKey);
            }

            this.State[key] = new Entry { LastLoggedAt = now };
            return true;
        }
    }

    /// <summary>Forget all throttled keys (for example after a successful tick breaks a failure streak).</summary>
    public void Reset()
    {
        lock (this.Sync)
            this.State.Clear();
    }


    /*********
    ** Private types
    *********/
    /// <summary>Throttle state for one key.</summary>
    private sealed class Entry
    {
        /// <summary>The tick count when the key was last logged.</summary>
        public long LastLoggedAt;

        /// <summary>How many identical errors were suppressed since the last log.</summary>
        public int Suppressed;
    }
}
