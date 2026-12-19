using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace HarmonyLib;

/// <summary>The entry point for creating and inspecting Harmony patches.</summary>
/// <remarks>
/// In the no-JIT facade every patch and unpatch operation is a diagnostic no-op: nothing is detoured and no code is
/// generated. <see cref="PatchAll()"/> and <see cref="Patch"/> still discover the requested patches and route each
/// request through <see cref="HarmonyRuntimeBridge.CheckPatch"/> (or its reflection fallback) so the host can confirm
/// that the patch was already applied offline and log anything unexpected.
/// </remarks>
public class Harmony
{
    /// <summary>Enable Harmony debug output. Present for API compatibility; the facade never emits debug IL.</summary>
    public static bool DEBUG;

    /// <summary>The unique identifier of this Harmony instance.</summary>
    public string Id { get; private set; }

    /// <summary>Create a Harmony instance with the given unique identifier.</summary>
    /// <param name="id">The Harmony owner ID (typically the mod's unique ID).</param>
    /// <exception cref="ArgumentException">The <paramref name="id"/> is null or empty.</exception>
    public Harmony(string id)
    {
        if (string.IsNullOrEmpty(id))
            throw new ArgumentException("id cannot be null or empty", nameof(id));

        this.Id = id;
    }

    /// <summary>Discover and check all attribute patch classes in the calling assembly as no-ops.</summary>
    /// <remarks>This method never applies a runtime patch; it only reports each discovered patch to the bridge.</remarks>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public void PatchAll()
    {
        this.PatchAssembly(ResolveCallingAssembly(Assembly.GetCallingAssembly(), nameof(this.PatchAll)), categoryFilter: null, uncategorizedOnly: false, nameof(this.PatchAll));
    }

    /// <summary>Discover and check all attribute patch classes in the given assembly as no-ops.</summary>
    /// <param name="assembly">The assembly to scan for Harmony patch classes.</param>
    /// <exception cref="ArgumentNullException">The <paramref name="assembly"/> is <c>null</c>.</exception>
    public void PatchAll(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        this.PatchAssembly(assembly, categoryFilter: null, uncategorizedOnly: false, nameof(this.PatchAll));
    }

    /// <summary>Discover and check all attribute patch classes in the assembly that contains the given type as no-ops.</summary>
    /// <param name="type">The type whose assembly is scanned for Harmony patch classes.</param>
    /// <exception cref="ArgumentNullException">The <paramref name="type"/> is <c>null</c>.</exception>
    /// <remarks>This overload is a facade convenience: the real Harmony 2.2.2/2.3.x API only has <see cref="PatchAll(Assembly)"/>.</remarks>
    public void PatchAll(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        this.PatchAssembly(type.Assembly, categoryFilter: null, uncategorizedOnly: false, nameof(this.PatchAll));
    }

    /// <summary>Discover and check all uncategorized attribute patch classes in the calling assembly as no-ops.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public void PatchAllUncategorized()
    {
        this.PatchAssembly(ResolveCallingAssembly(Assembly.GetCallingAssembly(), nameof(this.PatchAllUncategorized)), categoryFilter: null, uncategorizedOnly: true, nameof(this.PatchAllUncategorized));
    }

    /// <summary>Discover and check all uncategorized attribute patch classes in the given assembly as no-ops.</summary>
    /// <param name="assembly">The assembly to scan for Harmony patch classes.</param>
    /// <exception cref="ArgumentNullException">The <paramref name="assembly"/> is <c>null</c>.</exception>
    public void PatchAllUncategorized(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        this.PatchAssembly(assembly, categoryFilter: null, uncategorizedOnly: true, nameof(this.PatchAllUncategorized));
    }

    /// <summary>Discover and check all attribute patch classes with the given category in the calling assembly as no-ops.</summary>
    /// <param name="category">The patch category to select.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public void PatchCategory(string category)
    {
        ArgumentNullException.ThrowIfNull(category);
        this.PatchAssembly(ResolveCallingAssembly(Assembly.GetCallingAssembly(), nameof(this.PatchCategory)), categoryFilter: category, uncategorizedOnly: false, nameof(this.PatchCategory));
    }

    /// <summary>Discover and check all attribute patch classes with the given category in the given assembly as no-ops.</summary>
    /// <param name="assembly">The assembly to scan for Harmony patch classes.</param>
    /// <param name="category">The patch category to select.</param>
    /// <exception cref="ArgumentNullException">The <paramref name="assembly"/> or <paramref name="category"/> is <c>null</c>.</exception>
    public void PatchCategory(Assembly assembly, string category)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        ArgumentNullException.ThrowIfNull(category);
        this.PatchAssembly(assembly, categoryFilter: category, uncategorizedOnly: false, nameof(this.PatchCategory));
    }

    /// <summary>Create a patch processor for the given target method.</summary>
    /// <param name="original">The original method or constructor.</param>
    /// <returns>A new <see cref="PatchProcessor"/>.</returns>
    public PatchProcessor CreateProcessor(MethodBase original)
    {
        return new PatchProcessor(this, original);
    }

    /// <summary>Create a processor for an annotated patch class.</summary>
    /// <param name="type">The patch class.</param>
    /// <returns>A new <see cref="PatchClassProcessor"/>.</returns>
    public PatchClassProcessor CreateClassProcessor(Type type)
    {
        return new PatchClassProcessor(this, type);
    }

    /// <summary>Create a reverse patcher for a stand-in method.</summary>
    /// <param name="original">The original method or constructor.</param>
    /// <param name="standin">The stand-in method.</param>
    /// <returns>A new <see cref="ReversePatcher"/>.</returns>
    public ReversePatcher CreateReversePatcher(MethodBase original, HarmonyMethod standin)
    {
        return new ReversePatcher(this, original, standin);
    }

    /// <summary>Check manual patch methods for the given target; no runtime patch is applied.</summary>
    /// <param name="original">The original method or constructor.</param>
    /// <param name="prefix">An optional prefix method.</param>
    /// <param name="postfix">An optional postfix method.</param>
    /// <param name="transpiler">An optional transpiler method.</param>
    /// <param name="finalizer">An optional finalizer method.</param>
    /// <returns>The <paramref name="original"/> as a <see cref="MethodInfo"/> when it is a method, else <c>null</c>.</returns>
    public MethodInfo? Patch(MethodBase original, HarmonyMethod? prefix = null, HarmonyMethod? postfix = null, HarmonyMethod? transpiler = null, HarmonyMethod? finalizer = null)
    {
        return this.CreateProcessor(original)
            .AddPrefix(prefix)
            .AddPostfix(postfix)
            .AddTranspiler(transpiler)
            .AddFinalizer(finalizer)
            .Patch();
    }

    /// <summary>Reverse-patch a stand-in method. Not supported by the no-JIT facade.</summary>
    /// <param name="original">The original method or constructor.</param>
    /// <param name="standin">The stand-in method.</param>
    /// <param name="transpiler">An optional transpiler method.</param>
    /// <returns>Always <c>null</c>; a diagnostic is logged.</returns>
    public static MethodInfo? ReversePatch(MethodBase original, HarmonyMethod standin, MethodInfo? transpiler = null)
    {
        HarmonyRuntimePatcher.HandleUnsupported("<static>", nameof(ReversePatch), $"reverse patching {(original is null ? "<null>" : HarmonyTargetFormatter.FormatMethod(original))} is not supported in this no-JIT build.");
        return null;
    }

    /// <summary>Report a runtime unpatch-all request as unsupported; nothing is changed.</summary>
    /// <param name="harmonyID">The optional Harmony ID to restrict unpatching to, or <c>null</c> for all patches.</param>
    public void UnpatchAll(string? harmonyID = null)
    {
        HarmonyRuntimePatcher.HandleUnpatch(this.Id, nameof(this.UnpatchAll), $"harmonyID={harmonyID ?? "<all>"}");
    }

    /// <summary>Report a runtime unpatch request as unsupported; nothing is changed.</summary>
    /// <param name="original">The patched method or constructor.</param>
    /// <param name="type">The kind of patch to remove.</param>
    /// <param name="harmonyID">The Harmony ID to restrict unpatching to, or <c>"*"</c> for all.</param>
    public void Unpatch(MethodBase original, HarmonyPatchType type, string harmonyID = "*")
    {
        HarmonyRuntimePatcher.HandleUnpatch(this.Id, nameof(this.Unpatch), $"{type} {harmonyID} on {(original is null ? "<null>" : HarmonyTargetFormatter.FormatMethod(original))}");
    }

    /// <summary>Report a runtime unpatch request as unsupported; nothing is changed.</summary>
    /// <param name="original">The patched method or constructor.</param>
    /// <param name="patch">The patch method to remove.</param>
    public void Unpatch(MethodBase original, MethodInfo patch)
    {
        string patchText = patch is null ? "<null>" : HarmonyTargetFormatter.FormatPatchMethod(patch);
        HarmonyRuntimePatcher.HandleUnpatch(this.Id, nameof(this.Unpatch), $"{patchText} on {(original is null ? "<null>" : HarmonyTargetFormatter.FormatMethod(original))}");
    }

    /// <summary>Report a runtime unpatch request for a patch description as unsupported; nothing is changed.</summary>
    /// <param name="original">The patched method or constructor.</param>
    /// <param name="patch">The patch description to remove.</param>
    /// <remarks>This overload is a facade convenience; the real Harmony 2.2.2/2.3.x API has no <see cref="HarmonyMethod"/> unpatch overload.</remarks>
    public void Unpatch(MethodBase original, HarmonyMethod? patch)
    {
        if (patch?.method is not null)
        {
            this.Unpatch(original, patch.method);
            return;
        }

        HarmonyRuntimePatcher.HandleUnpatch(this.Id, nameof(this.Unpatch), $"<unknown> on {(original is null ? "<null>" : HarmonyTargetFormatter.FormatMethod(original))}");
    }

    /// <summary>Report a runtime unpatch request selected by target member kind as unsupported; nothing is changed.</summary>
    /// <param name="original">The patched method or constructor.</param>
    /// <param name="methodType">The optional target member kind.</param>
    /// <remarks>This overload is a facade convenience; the real Harmony 2.2.2/2.3.x API unpatch overloads are keyed by <see cref="HarmonyPatchType"/> and <see cref="MethodInfo"/>.</remarks>
    public void Unpatch(MethodBase original, MethodType? methodType)
    {
        HarmonyRuntimePatcher.HandleUnpatch(this.Id, nameof(this.Unpatch), $"{methodType?.ToString() ?? "All"} on {(original is null ? "<null>" : HarmonyTargetFormatter.FormatMethod(original))}");
    }

    /// <summary>Report a runtime category unpatch request as unsupported; nothing is changed.</summary>
    /// <param name="category">The patch category.</param>
    public void UnpatchCategory(string category)
    {
        HarmonyRuntimePatcher.HandleUnpatch(this.Id, nameof(this.UnpatchCategory), $"category={category ?? "<null>"}");
    }

    /// <summary>Report a runtime category unpatch request as unsupported; nothing is changed.</summary>
    /// <param name="assembly">The assembly to unpatch.</param>
    /// <param name="category">The patch category.</param>
    public void UnpatchCategory(Assembly assembly, string category)
    {
        HarmonyRuntimePatcher.HandleUnpatch(this.Id, nameof(this.UnpatchCategory), $"category={category ?? "<null>"} in {assembly?.GetName().Name ?? "<null>"}");
    }

    /// <summary>Check whether the offline plan contains an applied patch for the given Harmony owner ID.</summary>
    /// <param name="harmonyID">The Harmony owner ID.</param>
    /// <returns><c>true</c> if the bridge or reflection fallback reports an applied patch; else <c>false</c>.</returns>
    public static bool HasAnyPatches(string harmonyID)
    {
        if (string.IsNullOrEmpty(harmonyID))
            return false;
        return HarmonyRuntimeBridge.HasAnyPatchesCore(harmonyID);
    }

    /// <summary>Get patch information for a method. Always empty in the no-JIT facade.</summary>
    /// <param name="method">The method or constructor.</param>
    /// <returns>An empty <see cref="Patches"/> instance.</returns>
    public static Patches GetPatchInfo(MethodBase method)
    {
        return PatchProcessor.GetPatchInfo(method);
    }

    /// <summary>Get the methods this instance patched at runtime. Always empty in the no-JIT facade.</summary>
    /// <returns>An empty sequence.</returns>
    public IEnumerable<MethodBase> GetPatchedMethods()
    {
        return Array.Empty<MethodBase>();
    }

    /// <summary>Get all methods patched at runtime in the app domain. Always empty in the no-JIT facade.</summary>
    /// <returns>An empty sequence.</returns>
    public static IEnumerable<MethodBase> GetAllPatchedMethods()
    {
        return Array.Empty<MethodBase>();
    }

    /// <summary>Get the original method for a replacement method (no replacements exist in the facade).</summary>
    /// <param name="replacement">The replacement method.</param>
    /// <returns>The given method.</returns>
    /// <exception cref="ArgumentNullException">The <paramref name="replacement"/> is <c>null</c>.</exception>
    public static MethodBase GetOriginalMethod(MethodInfo replacement)
    {
        ArgumentNullException.ThrowIfNull(replacement);
        return replacement;
    }

    /// <summary>Get the method for a stack frame.</summary>
    /// <param name="frame">The stack frame.</param>
    /// <returns>The frame's method.</returns>
    /// <exception cref="ArgumentNullException">The <paramref name="frame"/> is <c>null</c>.</exception>
    public static MethodBase? GetMethodFromStackframe(StackFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        return frame.GetMethod();
    }

    /// <summary>Get the original method for a stack frame (identical to <see cref="GetMethodFromStackframe"/> in the facade).</summary>
    /// <param name="frame">The stack frame.</param>
    /// <returns>The frame's method.</returns>
    /// <exception cref="ArgumentNullException">The <paramref name="frame"/> is <c>null</c>.</exception>
    public static MethodBase? GetOriginalMethodFromStackframe(StackFrame frame)
    {
        return GetMethodFromStackframe(frame);
    }

    /// <summary>Get Harmony version information for the active instances.</summary>
    /// <param name="currentVersion">Receives the facade assembly version.</param>
    /// <returns>A dictionary containing this instance's ID mapped to the facade assembly version.</returns>
    public static Dictionary<string, Version> VersionInfo(out Version currentVersion)
    {
        return PatchProcessor.VersionInfo(out currentVersion);
    }

    /// <summary>Resolve the calling assembly for the parameterless PatchAll family of methods.</summary>
    /// <param name="callingAssembly">The value returned by <see cref="Assembly.GetCallingAssembly"/>.</param>
    /// <param name="callerName">The name of the public method which was called (for the stack-trace fallback).</param>
    /// <returns>The caller's assembly, falling back to a stack-trace lookup if the runtime reported the facade assembly.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Assembly ResolveCallingAssembly(Assembly callingAssembly, string callerName)
    {
        if (callingAssembly != typeof(Harmony).Assembly)
            return callingAssembly;

        try
        {
            // Some AOT runtimes cannot report the calling assembly reliably; walk the stack for the first non-facade frame.
            StackTrace trace = new();
            foreach (StackFrame frame in trace.GetFrames())
            {
                MethodBase? method = frame.GetMethod();
                Assembly? assembly = method?.ReflectedType?.Assembly ?? method?.Module.Assembly;
                if (assembly is not null && assembly != typeof(Harmony).Assembly)
                    return assembly;
            }
        }
        catch (Exception)
        {
            _ = callerName;
        }

        return callingAssembly;
    }

    /// <summary>Discover and check the attribute patch classes of an assembly.</summary>
    /// <param name="assembly">The assembly to scan.</param>
    /// <param name="categoryFilter">Only include patch classes whose category equals this value, or <c>null</c> for all.</param>
    /// <param name="uncategorizedOnly">Only include patch classes without a category.</param>
    /// <param name="operation">The operation name used in diagnostics.</param>
    private void PatchAssembly(Assembly assembly, string? categoryFilter, bool uncategorizedOnly, string operation)
    {
        List<HarmonyPatchRequest> requests = HarmonyPatchDiscovery.DiscoverAssembly(assembly, categoryFilter, uncategorizedOnly);
        foreach (HarmonyPatchRequest request in requests)
            HarmonyRuntimePatcher.HandlePatch(this.Id, request, operation);
    }
}
