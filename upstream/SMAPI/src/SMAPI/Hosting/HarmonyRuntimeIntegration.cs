#if SMAPI_NO_JIT
using System;
using System.Reflection;

namespace StardewModdingAPI.Hosting;

/// <summary>Connects the AOT-safe <c>0Harmony</c> stub facade to <see cref="HarmonyPlanRegistry"/> at runtime.</summary>
/// <remarks>
/// The no-JIT SMAPI build never references <c>0Harmony</c> at compile time. Instead, <see cref="ConfigureBridge"/>
/// looks up <c>HarmonyLib.HarmonyRuntimeBridge</c> in the already loaded (or AOT-registered) <c>0Harmony</c> facade
/// assembly and assigns plain BCL delegates which forward runtime <c>Harmony.PatchAll</c>/<c>Harmony.Patch</c> checks
/// to <see cref="HarmonyPlanRegistry.CheckRuntimePatch(string, string, HarmonyPatchKind, string)"/> and to the host log sink.
/// This is pure reflection: no dynamic code generation and no compile-time dependency on the facade.
/// </remarks>
public static class HarmonyRuntimeIntegration
{
    /*********
    ** Fields
    *********/
    /// <summary>The simple name of the stub facade assembly.</summary>
    public const string FacadeAssemblyName = "0Harmony";

    /// <summary>The full name of the facade host-bridge type.</summary>
    public const string BridgeTypeName = "HarmonyLib.HarmonyRuntimeBridge";

    /// <summary>Synchronizes access to the bridge state.</summary>
    private static readonly object Sync = new();

    /// <summary>The host log sink which receives facade diagnostics.</summary>
    private static Action<string>? LogSinkImpl;

    /// <summary>Whether the facade bridge was configured successfully.</summary>
    private static bool IsConfiguredImpl;


    /*********
    ** Accessors
    *********/
    /// <summary>Whether the bridge delegates were installed on the <c>0Harmony</c> facade.</summary>
    public static bool IsConfigured
    {
        get
        {
            lock (Sync)
                return IsConfiguredImpl;
        }
    }


    /*********
    ** Public methods
    *********/
    /// <summary>Install the plan-registry bridge delegates on the <c>0Harmony</c> facade if that assembly is loaded.</summary>
    /// <param name="logSink">The host log sink which receives facade diagnostics, or <c>null</c> to discard them.</param>
    /// <returns>Returns <c>true</c> if a loaded <c>0Harmony</c> facade was configured; else <c>false</c> (a missing facade is not an error).</returns>
    public static bool ConfigureBridge(Action<string>? logSink)
    {
        lock (Sync)
            LogSinkImpl = logSink;

        Type? bridgeType = FindBridgeType();
        if (bridgeType is null)
        {
            lock (Sync)
                IsConfiguredImpl = false;
            return false;
        }

        try
        {
            PropertyInfo? checkPatch = bridgeType.GetProperty("CheckPatch", BindingFlags.Public | BindingFlags.Static);
            PropertyInfo? logDiagnostic = bridgeType.GetProperty("LogDiagnostic", BindingFlags.Public | BindingFlags.Static);
            PropertyInfo? hasAnyPatches = bridgeType.GetProperty("HasAnyPatches", BindingFlags.Public | BindingFlags.Static);
            if (checkPatch is null)
            {
                lock (Sync)
                    IsConfiguredImpl = false;
                return false;
            }

            checkPatch.SetValue(null, new Func<string, string, string, string?, int>(CheckPatch));
            logDiagnostic?.SetValue(null, new Action<string>(LogDiagnostic));
            hasAnyPatches?.SetValue(null, new Func<string, bool>(HasAnyPatches));

            lock (Sync)
                IsConfiguredImpl = true;
            return true;
        }
        catch (Exception)
        {
            lock (Sync)
                IsConfiguredImpl = false;
            return false;
        }
    }

    /// <summary>Remove the bridge delegates from the <c>0Harmony</c> facade (intended for tests and repeated host initialization).</summary>
    public static void ResetBridge()
    {
        lock (Sync)
        {
            LogSinkImpl = null;
            IsConfiguredImpl = false;
        }

        Type? bridgeType = FindBridgeType();
        try
        {
            bridgeType?.GetMethod("Reset", BindingFlags.Public | BindingFlags.Static)?.Invoke(null, null);
        }
        catch (Exception)
        {
            // resetting a test bridge must not throw
        }
    }

    /// <summary>Bridge callback which checks a runtime Harmony patch request against <see cref="HarmonyPlanRegistry"/>.</summary>
    /// <param name="owner">The Harmony owner ID.</param>
    /// <param name="target">The formatted target member.</param>
    /// <param name="kind">The lowercase patch kind (<c>prefix</c>, <c>postfix</c>, <c>transpiler</c> or <c>finalizer</c>).</param>
    /// <param name="patchMethod">The formatted patch method, or <c>null</c>.</param>
    /// <returns>The numeric value of the matching <see cref="HarmonyRuntimePatchResult"/>.</returns>
    public static int CheckPatch(string owner, string target, string kind, string? patchMethod)
    {
        if (!Enum.TryParse(kind, ignoreCase: true, out HarmonyPatchKind parsedKind))
            return (int)HarmonyRuntimePatchResult.NotPlanned;

        return (int)HarmonyPlanRegistry.CheckRuntimePatch(owner ?? "", target ?? "", parsedKind, patchMethod);
    }

    /// <summary>Bridge callback which reports whether the loaded plan contains an applied patch for a Harmony owner ID.</summary>
    /// <param name="owner">The Harmony owner ID.</param>
    /// <returns><c>true</c> if an applied plan entry belongs to the owner; else <c>false</c>.</returns>
    public static bool HasAnyPatches(string owner)
    {
        if (string.IsNullOrWhiteSpace(owner))
            return false;

        foreach (HarmonyPatchPlanEntry entry in HarmonyPlanRegistry.Entries)
        {
            if (entry.Status != HarmonyPatchStatus.Applied)
                continue;

            if (string.Equals(entry.EffectiveOwner, owner, StringComparison.OrdinalIgnoreCase)
                || string.Equals(entry.ModId, owner, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    /// <summary>Bridge callback which forwards a facade diagnostic line to the host log sink.</summary>
    /// <param name="message">The diagnostic message.</param>
    public static void LogDiagnostic(string message)
    {
        Action<string>? sink;
        lock (Sync)
            sink = LogSinkImpl;

        if (sink is null)
            return;

        try
        {
            sink(message);
        }
        catch (Exception)
        {
            // a failing host log sink must not break a mod's Harmony call
        }
    }


    /*********
    ** Private methods
    *********/
    /// <summary>Find the <c>HarmonyLib.HarmonyRuntimeBridge</c> type in the loaded <c>0Harmony</c> facade assembly.</summary>
    /// <returns>The bridge type, or <c>null</c> if the facade isn't loaded (or isn't present in the image).</returns>
    private static Type? FindBridgeType()
    {
        Type? type = Type.GetType(BridgeTypeName + ", " + FacadeAssemblyName, throwOnError: false);
        if (type is not null)
            return type;

        foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (!string.Equals(assembly.GetName().Name, FacadeAssemblyName, StringComparison.Ordinal))
                continue;

            type = assembly.GetType(BridgeTypeName, throwOnError: false);
            if (type is not null)
                return type;
        }

        return null;
    }
}
#endif
