using System;
using Microsoft.Xna.Framework.Input;

namespace StardewModdingAPI.Hosting;

/// <summary>A ready-to-use <see cref="IPlatformHost"/> configuration with sensible defaults for the Switch embedded (no-JIT) SD layout.</summary>
/// <remarks>All paths default to the documented SD layout (<c>/switch/StardewMAPI-nx/...</c>, POSIX-rooted on the SD card without the <c>sdmc:</c> device prefix); override any of them for a different payload layout.</remarks>
public sealed record PlatformHostSettings : IPlatformHost
{
    /*********
    ** Paths
    *********/
    /// <inheritdoc />
    public string GamePath { get; init; } = "/switch/StardewMAPI-nx";

    /// <summary>The absolute path to the game's <c>Content</c> folder, or <c>null</c> to use <c>&lt;GamePath&gt;/Content</c>.</summary>
    public string? ContentPath { get; init; }

    /// <summary>The absolute path to SMAPI's internal files, or <c>null</c> to use <c>&lt;GamePath&gt;/smapi-internal</c>.</summary>
    public string? InternalFilesPath { get; init; }

    /// <inheritdoc />
    public string DataPath { get; init; } = "/switch/StardewMAPI-nx/home/.local/share/StardewValley";

    /// <inheritdoc />
    public string LogDir { get; init; } = "/switch/StardewMAPI-nx/logs";

    /// <inheritdoc />
    public string ModsPath { get; init; } = "/switch/StardewMAPI-nx/Mods";

    /// <inheritdoc />
    public string SavesPath { get; init; } = "/switch/StardewMAPI-nx/home/.config/StardewValley/Saves";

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
