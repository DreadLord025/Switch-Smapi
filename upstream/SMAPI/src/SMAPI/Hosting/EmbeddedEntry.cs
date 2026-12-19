#if SMAPI_NO_JIT
using System;
using StardewModdingAPI.Framework;

namespace StardewModdingAPI.Hosting;

/// <summary>The managed entry point for a host which embeds SMAPI in a no-JIT (AOT-only) runtime such as the StardewMAPI-nx Switch NRO.</summary>
/// <remarks>This type only exists in builds compiled with <c>SMAPI_NO_JIT</c>. It replaces the desktop <c>Program.Main</c> entry point.</remarks>
public static class EmbeddedEntry
{
    /// <summary>Initialize SMAPI with the given host and baked mod catalog, then run the game loop until the host exits.</summary>
    /// <param name="host">The host integration (paths, logging, exit callback, optional input hooks).</param>
    /// <param name="catalog">The static catalog of mods baked into the host image.</param>
    /// <exception cref="ArgumentNullException">The <paramref name="host"/> or <paramref name="catalog"/> is <c>null</c>.</exception>
    public static void Run(IPlatformHost host, IBakedModCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(catalog);

        // apply the host before any Constants/SCore access
        PlatformHost.Apply(host);
        HarmonyPlanRegistry.SetDiagnosticSink(host.LogSink);

        // load bake-time contracts exposed by the generated catalog
        if (catalog is IBakedProxyProvider proxyProvider)
            proxyProvider.RegisterInterfaceProxies();
        if (catalog is IBakedHarmonyPlanProvider planProvider)
            HarmonyPlanRegistry.LoadFromJson(planProvider.HarmonyPlanJson);

        // connect the optional AOT-safe 0Harmony stub facade (if present) to the loaded plan
        HarmonyRuntimeIntegration.ConfigureBridge(host.LogSink);

        SCore.RunEmbedded(host, catalog);
    }
}
#endif
