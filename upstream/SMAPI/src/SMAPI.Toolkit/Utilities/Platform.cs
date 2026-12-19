namespace StardewModdingAPI.Toolkit.Utilities;

/// <summary>The game's platform version.</summary>
public enum Platform
{
    /// <summary>The Android version of the game.</summary>
    Android,

    /// <summary>The Linux version of the game.</summary>
    Linux,

    /// <summary>The macOS version of the game.</summary>
    Mac,

    /// <summary>The Windows version of the game.</summary>
    Windows,

    /// <summary>The Nintendo Switch homebrew (AOT / no-JIT) build. Appended to keep the existing numeric values stable.</summary>
    Switch = 4
}
