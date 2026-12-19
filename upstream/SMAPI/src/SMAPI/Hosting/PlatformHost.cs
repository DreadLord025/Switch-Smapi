using System;
using Microsoft.Xna.Framework.Input;

namespace StardewModdingAPI.Hosting;

/// <summary>Provides ambient access to the active <see cref="IPlatformHost"/> for the embedded no-JIT build.</summary>
public static class PlatformHost
{
    /*********
    ** Fields
    *********/
    /// <summary>The fallback host used when no host has been applied yet.</summary>
    private static readonly IPlatformHost DefaultHost = new PlatformHostSettings();

    /// <summary>Synchronizes changes to <see cref="Current"/> (hosts normally apply once before startup).</summary>
    private static readonly object Sync = new();


    /*********
    ** Accessors
    *********/
    /// <summary>The active host implementation.</summary>
    public static IPlatformHost Current { get; private set; } = DefaultHost;


    /*********
    ** Public methods
    *********/
    /// <summary>Set the host implementation used by the embedded no-JIT engine.</summary>
    /// <param name="host">The host.</param>
    /// <exception cref="ArgumentNullException">The <paramref name="host"/> is <c>null</c>.</exception>
    public static void Apply(IPlatformHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        lock (Sync)
            Current = host;
    }

    /// <summary>Reset the active host to the built-in SD-layout defaults (intended for tests and repeated host initialization).</summary>
    public static void Reset()
    {
        lock (Sync)
            Current = DefaultHost;
    }

    /// <summary>Read the host-overridden gamepad state, if an <see cref="IPlatformHost.GamePadStateProvider"/> is configured.</summary>
    /// <param name="playerIndex">The player index (0-3).</param>
    /// <returns>Returns the host gamepad state, or <c>null</c> to use MonoGame's default state.</returns>
    public static GamePadState? GetGamePadState(int playerIndex = 0)
    {
        return Current.GamePadStateProvider?.Invoke(playerIndex);
    }

    /// <summary>Request gamepad rumble through the host's optional <see cref="IPlatformHost.Rumble"/> hook.</summary>
    /// <param name="playerIndex">The player index (0-3).</param>
    /// <param name="leftMotor">The left motor intensity (0-1).</param>
    /// <param name="rightMotor">The right motor intensity (0-1).</param>
    public static void Rumble(int playerIndex, float leftMotor, float rightMotor)
    {
        Current.Rumble?.Invoke(playerIndex, leftMotor, rightMotor);
    }
}
