using System;
using Microsoft.Xna.Framework.Input;

namespace StardewModdingAPI.Hosting;

/// <summary>Provides the host integration surface used when SMAPI runs embedded in a custom no-JIT host (such as the StardewMAPI-nx Switch NRO) instead of the desktop launcher.</summary>
/// <remarks>
/// The host must apply its implementation through <see cref="PlatformHost.Apply"/> before the first
/// access to <see cref="Constants"/> or <see cref="Framework.SCore"/>. Desktop builds ignore this
/// abstraction and keep their existing path/console behaviour.
/// </remarks>
public interface IPlatformHost
{
    /*********
    ** Paths
    *********/
    /// <summary>The absolute path to the game folder (for example <c>/switch/StardewMAPI-nx</c>).</summary>
    string GamePath { get; }

    /// <summary>The absolute path to the game's <c>Content</c> folder.</summary>
    string ContentPath { get; }

    /// <summary>The absolute path to the folder containing SMAPI's internal files (config, metadata, i18n).</summary>
    string InternalFilesPath { get; }

    /// <summary>The directory path containing Stardew Valley's app data (saves and error logs).</summary>
    string DataPath { get; }

    /// <summary>The directory path in which SMAPI writes its logs.</summary>
    string LogDir { get; }

    /// <summary>The default directory path in which baked mods' data files live.</summary>
    string ModsPath { get; }

    /// <summary>The directory path where all saves are stored.</summary>
    string SavesPath { get; }

    /*********
    ** Console and logging
    *********/
    /// <summary>Whether SMAPI should write log messages to the console. Hosts without a terminal leave this <c>false</c>.</summary>
    bool WriteToConsole => false;

    /// <summary>Whether SMAPI should listen for console input (commands). Hosts without a terminal leave this <c>false</c>.</summary>
    bool ListenForConsoleInput => false;

    /// <summary>An optional sink which receives every fully formatted log line (mirroring the log file), or <c>null</c> for file-only logging.</summary>
    Action<string>? LogSink => null;

    /*********
    ** Process lifetime
    *********/
    /// <summary>Called by SMAPI when the game/host should exit. In an embedded no-JIT host this should return control to the launcher instead of calling <see cref="Environment.Exit"/>.</summary>
    /// <param name="exitCode">The process exit code requested by SMAPI (<c>0</c> for a normal exit, <c>1</c> for a crash).</param>
    void Exit(int exitCode) { }

    /*********
    ** Optional input/rumble hooks
    *********/
    /// <summary>An optional hook which overrides MonoGame gamepad reads for the given player index (0-3). Return <c>null</c> to fall back to the default MonoGame input state.</summary>
    Func<int, GamePadState?>? GamePadStateProvider => null;

    /// <summary>An optional hook invoked when the host requests gamepad rumble (player index, left motor, right motor).</summary>
    Action<int, float, float>? Rumble => null;
}
