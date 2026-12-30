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
        {
            string planJson = planProvider.HarmonyPlanJson;
            bool parsed = HarmonyPlanRegistry.LoadFromJson(planJson);
            if (!parsed || (!string.IsNullOrWhiteSpace(planJson) && HarmonyPlanRegistry.Entries.Count == 0))
            {
                // A malformed/empty plan silently disables every pre-planned patch; surface it as a startup toast.
                ErrorOverlayBridge.Notify("Harmony plan error", "Baked Harmony patch plan failed to load - patches may not apply. See the SMAPI log.", isError: true, 20_000);
            }
        }

        // connect the optional AOT-safe 0Harmony stub facade (if present) to the loaded plan
        if (!HarmonyRuntimeIntegration.ConfigureBridge(host.LogSink) && HarmonyPlanRegistry.CountApplied > 0)
        {
            // The plan expects pre-applied patches but the 0Harmony facade bridge isn't available: mod Harmony calls will be no-ops.
            try
            {
                host.LogSink?.Invoke("<harmony> Harmony facade bridge was not configured although the plan has applied patches; runtime Harmony.Patch calls will not be recognized.");
            }
            catch
            {
                // a failing log sink must not abort startup
            }

            ErrorOverlayBridge.Notify("Harmony facade missing", "Mod Harmony patches may not be recognized - see the SMAPI log.", isError: true, 20_000);
        }

        SCore.RunEmbedded(host, catalog);
    }
}
#endif
