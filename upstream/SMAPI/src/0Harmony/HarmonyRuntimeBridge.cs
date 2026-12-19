using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;

namespace HarmonyLib;

/// <summary>Outcome codes returned by <see cref="HarmonyRuntimeBridge.CheckPatch"/>.</summary>
/// <remarks>
/// The numeric values mirror <c>StardewModdingAPI.Hosting.HarmonyRuntimePatchResult</c> (AlreadyApplied = 0,
/// Skipped = 1, Unsupported = 2, NotPlanned = 3) so the bridge can be wired with plain BCL delegate types.
/// </remarks>
public static class HarmonyRuntimePatchOutcome
{
    /// <summary>The requested patch is already applied in the baked IL, so the runtime call is a no-op.</summary>
    public const int AlreadyApplied = 0;

    /// <summary>The requested patch was planned but skipped by the baker.</summary>
    public const int Skipped = 1;

    /// <summary>The requested patch was planned but couldn't be applied offline.</summary>
    public const int Unsupported = 2;

    /// <summary>The requested patch isn't in the offline plan at all.</summary>
    public const int NotPlanned = 3;

    /// <summary>Get a readable name for an outcome code.</summary>
    /// <param name="outcome">The outcome code.</param>
    /// <returns>The name of the outcome.</returns>
    public static string Describe(int outcome)
    {
        return outcome switch
        {
            AlreadyApplied => nameof(AlreadyApplied),
            Skipped => nameof(Skipped),
            Unsupported => nameof(Unsupported),
            NotPlanned => nameof(NotPlanned),
            _ => $"Unknown({outcome})"
        };
    }
}

/// <summary>Bridge between the AOT-safe <c>0Harmony</c> facade and the host's offline Harmony patch plan.</summary>
/// <remarks>
/// <para>
/// The real Harmony library installs detours and generates IL at runtime, which is impossible in a no-JIT/AOT image.
/// In a no-JIT build the host (SMAPI's <c>HarmonyRuntimeIntegration</c> or the StardewMAPI-nx launcher) bakes the
/// supported patches into the assemblies offline and records them in a patch plan. Mods still call
/// <c>Harmony.PatchAll</c>/<c>Patch</c> at runtime; this facade routes every such call through the delegates below.
/// </para>
/// <para>Bridge contract (set from the host via reflection so SMAPI doesn't need a compile-time reference to 0Harmony):</para>
/// <list type="bullet">
///   <item><description><see cref="CheckPatch"/>: <c>(owner, target, kind, patchMethod) =&gt; outcome</c>. <c>kind</c> is
///   <c>"prefix"</c>, <c>"postfix"</c>, <c>"transpiler"</c> or <c>"finalizer"</c>; <c>patchMethod</c> is
///   <c>"Declaring.Type:Method"</c> or <c>null</c>; the result is one of the <see cref="HarmonyRuntimePatchOutcome"/> codes.</description></item>
///   <item><description><see cref="LogDiagnostic"/>: receives one human-readable diagnostic line for each runtime patch call.</description></item>
///   <item><description><see cref="HasAnyPatches"/>: optional; returns whether the plan contains an applied patch for the given Harmony owner ID.</description></item>
/// </list>
/// <para>
/// If <see cref="CheckPatch"/> is not set, the facade falls back to reflection lookup of
/// <c>StardewModdingAPI.Hosting.HarmonyPlanRegistry</c> in the loaded <c>StardewModdingAPI</c> assembly (no dynamic code),
/// and reports every outcome as <see cref="HarmonyRuntimePatchOutcome.NotPlanned"/> when no plan registry is available.
/// Diagnostics are always appended to <see cref="RecentDiagnostics"/>, even when no <see cref="LogDiagnostic"/> sink is set.
/// </para>
/// </remarks>
public static class HarmonyRuntimeBridge
{
    /// <summary>The maximum number of recent diagnostics retained for inspection.</summary>
    private const int MaxRecentDiagnostics = 128;

    /// <summary>Synchronizes access to the bridge state.</summary>
    private static readonly object Sync = new();

    /// <summary>Recent diagnostics, oldest first.</summary>
    private static readonly Queue<string> DiagnosticsImpl = new();

    /// <summary>Backing field for <see cref="CheckPatch"/>.</summary>
    private static Func<string, string, string, string?, int>? checkPatchImpl;

    /// <summary>Backing field for <see cref="LogDiagnostic"/>.</summary>
    private static Action<string>? logDiagnosticImpl;

    /// <summary>Backing field for <see cref="HasAnyPatches"/>.</summary>
    private static Func<string, bool>? hasAnyPatchesImpl;

    /// <summary>Checks a runtime patch request against the host's offline patch plan.</summary>
    /// <remarks>
    /// Arguments: Harmony owner ID, formatted target (<c>Namespace.Type::Method(ParamTypes)</c>), patch kind
    /// (<c>prefix</c>/<c>postfix</c>/<c>transpiler</c>/<c>finalizer</c>) and patch method (<c>Declaring.Type:Method</c> or <c>null</c>).
    /// Returns one of the <see cref="HarmonyRuntimePatchOutcome"/> codes.
    /// </remarks>
    public static Func<string, string, string, string?, int>? CheckPatch
    {
        get
        {
            lock (Sync)
                return checkPatchImpl;
        }
        set
        {
            lock (Sync)
                checkPatchImpl = value;
        }
    }

    /// <summary>Receives one human-readable diagnostic line for each runtime Harmony patch or unpatch call.</summary>
    public static Action<string>? LogDiagnostic
    {
        get
        {
            lock (Sync)
                return logDiagnosticImpl;
        }
        set
        {
            lock (Sync)
                logDiagnosticImpl = value;
        }
    }

    /// <summary>Optional check which returns whether the offline plan contains an applied patch for the given Harmony owner ID.</summary>
    public static Func<string, bool>? HasAnyPatches
    {
        get
        {
            lock (Sync)
                return hasAnyPatchesImpl;
        }
        set
        {
            lock (Sync)
                hasAnyPatchesImpl = value;
        }
    }

    /// <summary>Whether the host has configured a <see cref="CheckPatch"/> delegate.</summary>
    public static bool IsConfigured
    {
        get
        {
            lock (Sync)
                return checkPatchImpl is not null;
        }
    }

    /// <summary>A snapshot of the most recent diagnostics (oldest first), whether or not a <see cref="LogDiagnostic"/> sink is set.</summary>
    public static IReadOnlyList<string> RecentDiagnostics
    {
        get
        {
            lock (Sync)
                return DiagnosticsImpl.ToArray();
        }
    }

    /// <summary>Clear the retained diagnostics without changing the configured delegates.</summary>
    public static void ClearDiagnostics()
    {
        lock (Sync)
            DiagnosticsImpl.Clear();
    }

    /// <summary>Remove all configured delegates and retained diagnostics, and reset the reflection fallback cache.</summary>
    public static void Reset()
    {
        lock (Sync)
        {
            checkPatchImpl = null;
            logDiagnosticImpl = null;
            hasAnyPatchesImpl = null;
            DiagnosticsImpl.Clear();
        }
        HarmonyPlanReflectionFallback.Reset();
    }

    /// <summary>Record a diagnostic and forward it to the configured <see cref="LogDiagnostic"/> sink, if any.</summary>
    /// <param name="message">The diagnostic message.</param>
    internal static void Report(string message)
    {
        Action<string>? sink;
        lock (Sync)
        {
            if (DiagnosticsImpl.Count >= MaxRecentDiagnostics)
                DiagnosticsImpl.Dequeue();
            DiagnosticsImpl.Enqueue(message);
            sink = logDiagnosticImpl;
        }

        if (sink is null)
            return;

        try
        {
            sink(message);
        }
        catch
        {
            // a failing host log sink must never break a mod's Harmony call
        }
    }

    /// <summary>Check a patch request through the configured bridge delegate or the reflection fallback.</summary>
    /// <param name="owner">The Harmony owner ID.</param>
    /// <param name="target">The formatted target member.</param>
    /// <param name="kind">The lowercase patch kind.</param>
    /// <param name="patchMethod">The formatted patch method, or <c>null</c>.</param>
    /// <param name="usedBridge">Whether the host delegate was used (as opposed to the reflection fallback).</param>
    /// <returns>The outcome code.</returns>
    internal static int CheckPatchCore(string owner, string target, string kind, string? patchMethod, out bool usedBridge)
    {
        Func<string, string, string, string?, int>? checker = CheckPatch;
        if (checker is not null)
        {
            usedBridge = true;
            try
            {
                return checker(owner, target, kind, patchMethod);
            }
            catch
            {
                return HarmonyRuntimePatchOutcome.NotPlanned;
            }
        }

        usedBridge = false;
        return HarmonyPlanReflectionFallback.CheckPatch(owner, target, kind, patchMethod);
    }

    /// <summary>Check whether the plan contains an applied patch for the given Harmony owner ID.</summary>
    /// <param name="owner">The Harmony owner ID.</param>
    /// <returns><c>true</c> if an applied patch exists; else <c>false</c>.</returns>
    internal static bool HasAnyPatchesCore(string owner)
    {
        Func<string, bool>? checker = HasAnyPatches;
        if (checker is not null)
        {
            try
            {
                return checker(owner);
            }
            catch
            {
                return false;
            }
        }

        return HarmonyPlanReflectionFallback.HasAnyPatches(owner);
    }
}

/// <summary>
/// Reflection-only fallback used when the host didn't configure <see cref="HarmonyRuntimeBridge"/>.
/// Looks up <c>StardewModdingAPI.Hosting.HarmonyPlanRegistry</c> without referencing SMAPI and without emitting code.
/// </summary>
internal static class HarmonyPlanReflectionFallback
{
    /// <summary>The simple name of the SMAPI assembly which hosts the plan registry.</summary>
    private const string SmapiAssemblyName = "StardewModdingAPI";

    /// <summary>The full name of the plan registry type.</summary>
    private const string RegistryTypeName = "StardewModdingAPI.Hosting.HarmonyPlanRegistry";

    /// <summary>Synchronizes access to the cached reflection lookups.</summary>
    private static readonly object Sync = new();

    /// <summary>The cached <c>CheckRuntimePatch</c> method, if resolved.</summary>
    private static MethodInfo? checkRuntimePatchMethod;

    /// <summary>The cached <c>Entries</c> property, if resolved.</summary>
    private static PropertyInfo? entriesProperty;

    /// <summary>The cached <c>HarmonyPatchStatus</c> enum type, if resolved.</summary>
    private static Type? patchStatusEnumType;

    /// <summary>Clear the cached reflection lookups.</summary>
    internal static void Reset()
    {
        lock (Sync)
        {
            checkRuntimePatchMethod = null;
            entriesProperty = null;
            patchStatusEnumType = null;
        }
    }

    /// <summary>Call <c>HarmonyPlanRegistry.CheckRuntimePatch</c> through reflection.</summary>
    /// <param name="owner">The Harmony owner ID.</param>
    /// <param name="target">The formatted target member.</param>
    /// <param name="kind">The lowercase patch kind.</param>
    /// <param name="patchMethod">The formatted patch method, or <c>null</c>.</param>
    /// <returns>The outcome code, or <see cref="HarmonyRuntimePatchOutcome.NotPlanned"/> when unavailable.</returns>
    internal static int CheckPatch(string owner, string target, string kind, string? patchMethod)
    {
        MethodInfo? method = GetCheckRuntimePatchMethod();
        if (method is null)
            return HarmonyRuntimePatchOutcome.NotPlanned;

        try
        {
            ParameterInfo[] parameters = method.GetParameters();
            if (parameters.Length < 3)
                return HarmonyRuntimePatchOutcome.NotPlanned;

            object kindValue = Enum.Parse(parameters[2].ParameterType, kind, ignoreCase: true);
            object?[] args = parameters.Length >= 4
                ? new object?[] { owner, target, kindValue, patchMethod }
                : new object?[] { owner, target, kindValue };
            object? result = method.Invoke(null, args);
            return result is null
                ? HarmonyRuntimePatchOutcome.NotPlanned
                : Convert.ToInt32(result, CultureInfo.InvariantCulture);
        }
        catch
        {
            return HarmonyRuntimePatchOutcome.NotPlanned;
        }
    }

    /// <summary>Read <c>HarmonyPlanRegistry.Entries</c> through reflection and look for an applied patch from the given owner.</summary>
    /// <param name="owner">The Harmony owner ID.</param>
    /// <returns><c>true</c> if an applied plan entry belongs to the owner; else <c>false</c>.</returns>
    internal static bool HasAnyPatches(string owner)
    {
        if (string.IsNullOrWhiteSpace(owner))
            return false;

        Type? registryType = FindRegistryType();
        if (registryType is null)
            return false;

        try
        {
            PropertyInfo? entries = GetEntriesProperty(registryType);
            if (entries is null)
                return false;

            object? value = entries.GetValue(null);
            if (value is not IEnumerable entriesEnumerable)
                return false;

            int appliedValue = patchStatusEnumType is not null && Enum.GetUnderlyingType(patchStatusEnumType) == typeof(int)
                ? (int)Enum.Parse(patchStatusEnumType, "Applied")
                : 0;

            foreach (object? entry in entriesEnumerable)
            {
                if (entry is null)
                    continue;

                Type entryType = entry.GetType();
                string? entryOwner = ReadString(entryType, entry, "EffectiveOwner")
                    ?? ReadString(entryType, entry, "Owner")
                    ?? ReadString(entryType, entry, "ModId");
                if (entryOwner is null || !string.Equals(entryOwner, owner, StringComparison.OrdinalIgnoreCase))
                    continue;

                object? status = entryType.GetProperty("Status", BindingFlags.Instance | BindingFlags.Public)?.GetValue(entry)
                    ?? entryType.GetField("Status", BindingFlags.Instance | BindingFlags.Public)?.GetValue(entry);
                if (status is null || Convert.ToInt32(status, CultureInfo.InvariantCulture) == appliedValue)
                    return true;
            }
        }
        catch
        {
            // reflection over a partially loaded SMAPI assembly must not break mod calls
        }

        return false;
    }

    /// <summary>Resolve and cache the <c>CheckRuntimePatch</c> method.</summary>
    /// <returns>The method, or <c>null</c> if SMAPI is not loaded.</returns>
    private static MethodInfo? GetCheckRuntimePatchMethod()
    {
        lock (Sync)
        {
            if (checkRuntimePatchMethod is not null)
                return checkRuntimePatchMethod;

            Type? registryType = FindRegistryType();
            if (registryType is null)
                return null;

            foreach (MethodInfo candidate in registryType.GetMethods(BindingFlags.Public | BindingFlags.Static))
            {
                if (candidate.Name == "CheckRuntimePatch" && candidate.GetParameters().Length >= 3)
                {
                    checkRuntimePatchMethod = candidate;
                    break;
                }
            }

            entriesProperty ??= registryType.GetProperty("Entries", BindingFlags.Public | BindingFlags.Static);
            patchStatusEnumType ??= registryType.Assembly.GetType("StardewModdingAPI.Hosting.HarmonyPatchStatus", throwOnError: false);
            return checkRuntimePatchMethod;
        }
    }

    /// <summary>Resolve and cache the <c>Entries</c> property.</summary>
    /// <param name="registryType">The plan registry type.</param>
    /// <returns>The property, or <c>null</c>.</returns>
    private static PropertyInfo? GetEntriesProperty(Type registryType)
    {
        lock (Sync)
        {
            entriesProperty ??= registryType.GetProperty("Entries", BindingFlags.Public | BindingFlags.Static);
            patchStatusEnumType ??= registryType.Assembly.GetType("StardewModdingAPI.Hosting.HarmonyPatchStatus", throwOnError: false);
            return entriesProperty;
        }
    }

    /// <summary>Find the plan registry type in the loaded SMAPI assembly.</summary>
    /// <returns>The type, or <c>null</c> if the assembly or type isn't loaded.</returns>
    private static Type? FindRegistryType()
    {
        Type? type = Type.GetType(RegistryTypeName + ", " + SmapiAssemblyName, throwOnError: false);
        if (type is not null)
            return type;

        foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (!string.Equals(assembly.GetName().Name, SmapiAssemblyName, StringComparison.Ordinal))
                continue;

            type = assembly.GetType(RegistryTypeName, throwOnError: false);
            if (type is not null)
                return type;
        }

        return null;
    }

    /// <summary>Read a string property or field from an entry object.</summary>
    /// <param name="entryType">The entry type.</param>
    /// <param name="entry">The entry object.</param>
    /// <param name="memberName">The property or field name.</param>
    /// <returns>The string value, or <c>null</c>.</returns>
    private static string? ReadString(Type entryType, object entry, string memberName)
    {
        object? value = entryType.GetProperty(memberName, BindingFlags.Instance | BindingFlags.Public)?.GetValue(entry)
            ?? entryType.GetField(memberName, BindingFlags.Instance | BindingFlags.Public)?.GetValue(entry);
        return value as string;
    }
}
