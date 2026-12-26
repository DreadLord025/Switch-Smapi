using System;

namespace StardewModdingAPI.Framework;

/// <summary>Runtime kill switch for the allocation-free per-update SMAPI paths.</summary>
internal static class UpdateTuning
{
    /// <summary>Whether the fast per-update paths are enabled (default). Set <c>STARDEWMAPI_SMAPI_FAST_UPDATE=0</c> to restore the legacy paths (A/B switch).</summary>
    public static readonly bool FastUpdate = !string.Equals(Environment.GetEnvironmentVariable("STARDEWMAPI_SMAPI_FAST_UPDATE"), "0", StringComparison.Ordinal);
}
