using System;
using Microsoft.Xna.Framework.Input;

namespace StardewModdingAPI.Hosting;

/// <summary>A ready-to-use <see cref="IPlatformHost"/> configuration with sensible defaults for the Switch embedded (no-JIT) SD layout.</summary>
/// <remarks>All paths default to the documented SD layout (<c>sdmc:/stardew/...</c>); override any of them for a different payload layout.</remarks>
public sealed record PlatformHostSettings : IPlatformHost
{
    /*********
    ** Paths
    *********/
    /// <inheritdoc />
    public string GamePath { get; init; } = "sdmc:/stardew";

    /// <summary>The absolute path to the game's <c>Content</c> folder, or <c>null</c> to use <c>&lt;GamePath&gt;/Content</c>.</summary>
    public string? ContentPath { get; init; }

    /// <summary>The absolute path to SMAPI's internal files, or <c>null</c> to use <c>&lt;GamePath&gt;/smapi-internal</c>.</summary>
    public string? InternalFilesPath { get; init; }

    /// <inheritdoc />
    public string DataPath { get; init; } = "sdmc:/stardew/data";

    /// <inheritdoc />
    public string LogDir { get; init; } = "sdmc:/stardew/logs";

    /// <inheritdoc />
    public string ModsPath { get; init; } = "sdmc:/stardew/Mods";

    /// <inheritdoc />
    public string SavesPath { get; init; } = "sdmc:/stardew/Saves";

    /*********
    ** Console and logging
    *********/
    /// <inheritdoc />
    public bool WriteToConsole { get; init; }

    /// <inheritdoc />
    public bool ListenForConsoleInput { get; init; }

    /// <inheritdoc />
    public Action<string>? LogSink { get; init; }

    /*********
    ** Process lifetime
    *********/
    /// <summary>An optional callback invoked by <see cref="IPlatformHost.Exit"/>, or <c>null</c> to simply return control to the caller.</summary>
    public Action<int>? ExitCallback { get; init; }

    /*********
    ** Optional input/rumble hooks
    *********/
    /// <inheritdoc />
    public Func<int, GamePadState?>? GamePadStateProvider { get; init; }

    /// <inheritdoc />
    public Action<int, float, float>? Rumble { get; init; }


    /*********
    ** Explicit interface implementation
    *********/
    /// <inheritdoc />
    string IPlatformHost.ContentPath => this.ContentPath ?? $"{this.GamePath.TrimEnd('/')}/Content";

    /// <inheritdoc />
    string IPlatformHost.InternalFilesPath => this.InternalFilesPath ?? $"{this.GamePath.TrimEnd('/')}/smapi-internal";

    /// <inheritdoc />
    void IPlatformHost.Exit(int exitCode)
    {
        this.ExitCallback?.Invoke(exitCode);
    }
}
