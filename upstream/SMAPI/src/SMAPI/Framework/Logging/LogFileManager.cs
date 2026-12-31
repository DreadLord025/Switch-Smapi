using System;
using System.IO;

namespace StardewModdingAPI.Framework.Logging;

/// <summary>Manages reading and writing to log file.</summary>
internal class LogFileManager : IDisposable
{
    /*********
    ** Fields
    *********/
    /// <summary>The underlying stream writer, or <see langword="null"/> when the log file couldn't be opened.</summary>
    private readonly StreamWriter? Stream;

    /// <summary>Synchronizes writes/disposal so background mod threads can't corrupt the stream or race shutdown.</summary>
    private readonly object Sync = new();

    /// <summary>The full path of the log file, used in the one-shot fallback message when writing fails.</summary>
    private readonly string FallbackName;

    /// <summary>Whether a write failed and further writes are disabled.</summary>
    private bool Failed;

    /// <summary>Whether the writer was disposed.</summary>
    private bool Disposed;


    /*********
    ** Accessors
    *********/
    /// <summary>The full path to the log file being written.</summary>
    public string Path { get; }


    /*********
    ** Public methods
    *********/
    /// <summary>Construct an instance.</summary>
    /// <param name="path">The log file to write.</param>
    /// <remarks>Logging is diagnostic-only: a missing/read-only/full SD card disables the file writer after one fallback note instead of aborting startup.</remarks>
    public LogFileManager(string path)
    {
        this.Path = path;
        this.FallbackName = System.IO.Path.GetFileName(path);

        try
        {
            // create log directory if needed
            string? logDir = System.IO.Path.GetDirectoryName(path);
            if (string.IsNullOrEmpty(logDir))
                throw new IOException($"The log path '{path}' has no parent directory.");
            Directory.CreateDirectory(logDir);

            // open log file stream
            this.Stream = new StreamWriter(path, append: false) { AutoFlush = true };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException)
        {
            this.Stream = null;
            this.Failed = true;
            try
            {
                Console.Error.WriteLine($"[smapi] couldn't open '{this.FallbackName}' for writing; SMAPI continues without a log file: {ex.Message}");
            }
            catch
            {
                // there is no console on the Switch; nothing else we can do
            }
        }
    }

    /// <summary>Write a message to the log. Thread-safe and guaranteed not to throw: a failing SD card disables the file writer after one fallback note.</summary>
    /// <param name="message">The message to log.</param>
    public void WriteLine(string message)
    {
        lock (this.Sync)
        {
            if (this.Disposed || this.Failed)
                return;

            try
            {
                // always use Windows-style line endings for convenience
                // (Linux/macOS editors are fine with them, Windows editors often require them)
                this.Stream!.Write(message + "\r\n");
            }
            catch (Exception ex)
            {
                // An SD full/removed error must never escape a catch block and turn a handled error into a crash.
                this.Failed = true;
                try
                {
                    Console.Error.WriteLine($"[smapi] writing '{this.FallbackName}' failed; further SMAPI log-file writes are disabled until restart: {ex.Message}");
                }
                catch
                {
                    // there is no console on the Switch; nothing else we can do
                }
            }
        }
    }

    /// <summary>Release all resources.</summary>
    public void Dispose()
    {
        lock (this.Sync)
        {
            if (this.Disposed)
                return;
            this.Disposed = true;
            try
            {
                this.Stream?.Dispose();
            }
            catch
            {
                // a failing flush on shutdown must not mask the original exit reason
            }
        }
    }
}
