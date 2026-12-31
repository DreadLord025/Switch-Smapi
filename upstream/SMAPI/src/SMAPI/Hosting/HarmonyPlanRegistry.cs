using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;

namespace StardewModdingAPI.Hosting;

/// <summary>The kind of Harmony patch recorded in the offline patch plan.</summary>
public enum HarmonyPatchKind
{
    /// <summary>A prefix patch which runs before the original method.</summary>
    Prefix,

    /// <summary>A postfix patch which runs after the original method.</summary>
    Postfix,

    /// <summary>A transpiler which rewrites the original method's IL.</summary>
    Transpiler,

    /// <summary>A finalizer which wraps the original method in a try/catch.</summary>
    Finalizer
}

/// <summary>Whether an offline-planned Harmony patch was applied to the baked assemblies.</summary>
public enum HarmonyPatchStatus
{
    /// <summary>The patch was applied to the baked IL.</summary>
    Applied,

    /// <summary>The patch was discovered but deliberately skipped by the baker.</summary>
    Skipped,

    /// <summary>The patch was discovered but couldn't be applied offline.</summary>
    Unsupported
}

/// <summary>The result of matching a runtime Harmony patch call against the offline patch plan.</summary>
public enum HarmonyRuntimePatchResult
{
    /// <summary>The requested patch is already applied in the baked IL, so the runtime call is a no-op.</summary>
    AlreadyApplied,

    /// <summary>The requested patch was planned but skipped by the baker.</summary>
    Skipped,

    /// <summary>The requested patch was planned but couldn't be applied offline.</summary>
    Unsupported,

    /// <summary>The requested patch isn't in the offline plan at all.</summary>
    NotPlanned
}

/// <summary>One Harmony patch recorded in the bake-time patch plan (see <c>patch-plan.json</c> in the SMAPI AOT research report).</summary>
public sealed record HarmonyPatchPlanEntry
{
    /// <summary>The unique ID of the mod which owns the patch (or <c>SMAPI</c> for SMAPI's own patches).</summary>
    public string ModId { get; init; } = "";

    /// <summary>The Harmony instance ID recorded for the patch, if different from <see cref="ModId"/>.</summary>
    public string Owner { get; init; } = "";

    /// <summary>The patched target, for example <c>StardewValley.Game1::Update(Microsoft.Xna.Framework.GameTime)</c>.</summary>
    public string Target { get; init; } = "";

    /// <summary>The simple name of the assembly containing the target, if known.</summary>
    public string? TargetAssembly { get; init; }

    /// <summary>The patch kind.</summary>
    public HarmonyPatchKind Kind { get; init; }

    /// <summary>The full name of the patch method (for example <c>Author.Mod.Patches:Update_Prefix</c>).</summary>
    public string PatchMethod { get; init; } = "";

    /// <summary>The Harmony priority used to order patches on the same target.</summary>
    public int Priority { get; init; } = 400;

    /// <summary>The Harmony owner IDs this patch must run before.</summary>
    public IReadOnlyList<string> Before { get; init; } = Array.Empty<string>();

    /// <summary>The Harmony owner IDs this patch must run after.</summary>
    public IReadOnlyList<string> After { get; init; } = Array.Empty<string>();

    /// <summary>The Harmony patch category, if any.</summary>
    public string? Category { get; init; }

    /// <summary>How the patch was discovered (for example <c>attribute+PatchAll</c> or <c>manual</c>).</summary>
    public string Discovery { get; init; } = "";

    /// <summary>Whether the baker applied the patch offline.</summary>
    public HarmonyPatchStatus Status { get; init; } = HarmonyPatchStatus.Applied;

    /// <summary>The reason the patch was skipped or unsupported, if applicable.</summary>
    public string? Reason { get; init; }

    /// <summary>Get the Harmony owner ID used for ordering and reporting.</summary>
    public string EffectiveOwner => !string.IsNullOrWhiteSpace(this.Owner) ? this.Owner : this.ModId;
}

/// <summary>The AOT-safe registry of Harmony patches pre-applied offline, consumed at runtime by the no-JIT Harmony facade and diagnostics.</summary>
/// <remarks>
/// In a no-JIT build, the real Harmony/MonoMod detour engine is never executed. Mods which still call
/// <c>Harmony.PatchAll</c> or <c>Harmony.Patch</c> at runtime are backed by the stub <c>0Harmony</c> facade
/// (or call-site rewrites): the facade queries <see cref="CheckRuntimePatch"/>, treats <see cref="HarmonyRuntimePatchResult.AlreadyApplied"/>
/// as a successful no-op, and logs a diagnostic for <see cref="HarmonyRuntimePatchResult.NotPlanned"/> or
/// <see cref="HarmonyRuntimePatchResult.Unsupported"/>. The offline baker feeds the plan by generating a
/// catalog which implements <see cref="IBakedHarmonyPlanProvider"/> (JSON) or calls <see cref="Load"/> directly.
/// </remarks>
public static class HarmonyPlanRegistry
{
    /*********
    ** Fields
    *********/
    /// <summary>Synchronizes access to the plan state.</summary>
    private static readonly object Sync = new();

    /// <summary>The plan entries in bake order.</summary>
    private static HarmonyPatchPlanEntry[] EntriesImpl = Array.Empty<HarmonyPatchPlanEntry>();

    /// <summary>An index of plan entries by (owner, target, kind).</summary>
    private static readonly Dictionary<(string Owner, string Target, HarmonyPatchKind Kind), List<HarmonyPatchPlanEntry>> Index = new();

    /// <summary>Optional JSON serializer settings which accept enum names as strings.</summary>
    private static readonly JsonSerializerSettings JsonSettings = new() { Converters = { new StringEnumConverter() } };

    /// <summary>An optional diagnostics sink for plan parsing/loading messages.</summary>
    private static Action<string>? DiagnosticSink;


    /*********
    ** Accessors
    *********/
    /// <summary>All plan entries in bake order.</summary>
    public static IReadOnlyList<HarmonyPatchPlanEntry> Entries
    {
        get
        {
            lock (Sync)
                return EntriesImpl;
        }
    }

    /// <summary>The number of plan entries which were applied offline.</summary>
    public static int CountApplied
    {
        get
        {
            lock (Sync)
                return EntriesImpl.Count(entry => entry.Status == HarmonyPatchStatus.Applied);
        }
    }

    /// <summary>The number of plan entries which couldn't be applied offline.</summary>
    public static int CountUnsupported
    {
        get
        {
            lock (Sync)
                return EntriesImpl.Count(entry => entry.Status == HarmonyPatchStatus.Unsupported);
        }
    }

    /// <summary>The number of plan entries which were skipped by the baker.</summary>
    public static int CountSkipped
    {
        get
        {
            lock (Sync)
                return EntriesImpl.Count(entry => entry.Status == HarmonyPatchStatus.Skipped);
        }
    }


    /*********
    ** Public methods
    *********/
    /// <summary>Set an optional sink which receives diagnostics for plan parsing and loading.</summary>
    /// <param name="sink">The diagnostics sink, or <c>null</c> to discard diagnostics.</param>
    public static void SetDiagnosticSink(Action<string>? sink)
    {
        lock (Sync)
            DiagnosticSink = sink;
    }

    /// <summary>Replace the loaded plan with the given entries.</summary>
    /// <param name="entries">The plan entries in bake order.</param>
    /// <exception cref="ArgumentNullException">The <paramref name="entries"/> is <c>null</c>.</exception>
    public static void Load(IEnumerable<HarmonyPatchPlanEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);

        HarmonyPatchPlanEntry[] rawEntries = entries.ToArray();
        Dictionary<(string Owner, string Target, HarmonyPatchKind Kind), List<HarmonyPatchPlanEntry>> index = new();
        var cleanedEntries = new List<HarmonyPatchPlanEntry>(rawEntries.Length);

        foreach (HarmonyPatchPlanEntry entry in rawEntries)
        {
            if (entry is null)
                continue; // tolerate a null entry instead of crashing the host during plan loading

            cleanedEntries.Add(entry);
            var key = (entry.EffectiveOwner, NormalizeTarget(entry.Target), entry.Kind);
            if (!index.TryGetValue(key, out List<HarmonyPatchPlanEntry>? list))
                index[key] = list = new List<HarmonyPatchPlanEntry>();
            list.Add(entry);
        }

        HarmonyPatchPlanEntry[] array = cleanedEntries.ToArray();
        lock (Sync)
        {
            EntriesImpl = array;
            Index.Clear();
            foreach (var pair in index)
                Index[pair.Key] = pair.Value;
        }
    }

    /// <summary>Replace the loaded plan with entries parsed from <c>patch-plan.json</c>-shaped JSON.</summary>
    /// <param name="json">The JSON array of plan entries (enum values may be strings or numbers).</param>
    /// <returns><see langword="true"/> if the JSON was empty or parsed successfully; <see langword="false"/> if it was malformed (the registry is left empty and a diagnostic is written).</returns>
    /// <remarks>Malformed JSON is reported to the diagnostic sink and leaves the registry empty rather than crashing startup.</remarks>
    public static bool LoadFromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            Load(Array.Empty<HarmonyPatchPlanEntry>());
            return true;
        }

        HarmonyPatchPlanEntry?[]? entries;
        try
        {
            entries = JsonConvert.DeserializeObject<HarmonyPatchPlanEntry?[]>(json, JsonSettings);
            if (entries is null)
                throw new JsonException("The plan JSON is null.");
            if (Array.Exists(entries, entry => entry is null))
                throw new JsonException("The plan contains null entries.");

            Load(Array.ConvertAll(entries, entry => entry!));
            return true;
        }
        catch (Exception ex)
        {
            WriteDiagnostic($"Failed to parse the baked Harmony patch plan; no patches are registered. Error: {ex.Message}");
            Load(Array.Empty<HarmonyPatchPlanEntry>());
            return false;
        }
    }

    /// <summary>Remove all plan entries and the diagnostic sink (intended for tests and repeated host initialization).</summary>
    public static void Reset()
    {
        lock (Sync)
        {
            EntriesImpl = Array.Empty<HarmonyPatchPlanEntry>();
            Index.Clear();
            DiagnosticSink = null;
        }
    }

    /// <summary>Find the plan entry matching a Harmony patch request.</summary>
    /// <param name="owner">The Harmony owner/instance ID, or an empty string to match any owner.</param>
    /// <param name="target">The patched target string.</param>
    /// <param name="kind">The patch kind.</param>
    /// <param name="entry">The matching plan entry, if any.</param>
    /// <param name="patchMethod">The patch method name to match, or <c>null</c> to match any patch method for the target/kind.</param>
    /// <returns>Returns <c>true</c> if a matching plan entry was found; else <c>false</c>.</returns>
    public static bool TryGetEntry(string? owner, string? target, HarmonyPatchKind kind, out HarmonyPatchPlanEntry? entry, string? patchMethod = null)
    {
        entry = null;
        if (string.IsNullOrWhiteSpace(target))
            return false;

        HarmonyPatchPlanEntry[] matches;
        string normalizedTarget = NormalizeTarget(target);
        lock (Sync)
        {
            List<HarmonyPatchPlanEntry> candidateMatches = new();

            if (!string.IsNullOrWhiteSpace(owner))
            {
                if (Index.TryGetValue((owner, normalizedTarget, kind), out List<HarmonyPatchPlanEntry>? exactOwner))
                    candidateMatches.AddRange(exactOwner);
            }
            else
            {
                foreach (var pair in Index)
                {
                    if (pair.Key.Target == normalizedTarget && pair.Key.Kind == kind)
                        candidateMatches.AddRange(pair.Value);
                }
            }

            matches = candidateMatches.ToArray();
        }

        if (matches.Length == 0)
            return false;

        HarmonyPatchPlanEntry selected;
        if (!string.IsNullOrWhiteSpace(patchMethod))
        {
            selected = matches.FirstOrDefault(p => string.Equals(p.PatchMethod, patchMethod, StringComparison.Ordinal))
                ?? matches.FirstOrDefault(p => p.PatchMethod?.EndsWith(patchMethod, StringComparison.Ordinal) == true)
                ?? matches[0];
        }
        else
        {
            selected = matches.FirstOrDefault(p => p.Status == HarmonyPatchStatus.Applied) ?? matches[0];
        }

        entry = selected;
        return true;
    }

    /// <summary>Check a runtime Harmony patch call against the offline plan.</summary>
    /// <param name="owner">The Harmony owner/instance ID.</param>
    /// <param name="target">The patched target string.</param>
    /// <param name="kind">The patch kind.</param>
    /// <param name="patchMethod">The patch method name, if known.</param>
    /// <returns>Returns how the runtime facade should treat the call.</returns>
    public static HarmonyRuntimePatchResult CheckRuntimePatch(string owner, string target, HarmonyPatchKind kind, string? patchMethod = null)
    {
        if (!TryGetEntry(owner, target, kind, out HarmonyPatchPlanEntry? entry, patchMethod) || entry is null)
            return HarmonyRuntimePatchResult.NotPlanned;

        return entry.Status switch
        {
            HarmonyPatchStatus.Applied => HarmonyRuntimePatchResult.AlreadyApplied,
            HarmonyPatchStatus.Skipped => HarmonyRuntimePatchResult.Skipped,
            HarmonyPatchStatus.Unsupported => HarmonyRuntimePatchResult.Unsupported,
            _ => HarmonyRuntimePatchResult.NotPlanned
        };
    }

    /// <summary>Get a one-line human-readable summary of the loaded plan for startup logs.</summary>
    public static string GetSummary()
    {
        HarmonyPatchPlanEntry[] entries;
        lock (Sync)
            entries = EntriesImpl;

        if (entries.Length == 0)
            return "No Harmony patches are pre-applied in this no-JIT build.";

        int applied = entries.Count(p => p.Status == HarmonyPatchStatus.Applied);
        int skipped = entries.Count(p => p.Status == HarmonyPatchStatus.Skipped);
        int unsupported = entries.Count(p => p.Status == HarmonyPatchStatus.Unsupported);
        int modCount = entries
            .Where(p => p.Status == HarmonyPatchStatus.Applied)
            .Select(p => p.ModId)
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count();

        string summary = $"Pre-applied {applied} Harmony patch{(applied == 1 ? "" : "es")} from {modCount} mod{(modCount == 1 ? "" : "s")}";
        if (skipped > 0)
            summary += $"; {skipped} skipped";
        if (unsupported > 0)
            summary += $"; {unsupported} unsupported";
        return summary + ".";
    }


    /*********
    ** Private methods
    *********/
    /// <summary>Normalize a target string so Cecil-style ('/') and reflection-style ('+') nested type names match.</summary>
    /// <param name="target">The target string.</param>
    /// <returns>The normalized target string.</returns>
    private static string NormalizeTarget(string? target) => (target ?? "").Replace('/', '+');

    /// <summary>Write a diagnostic message to the configured sink.</summary>
    /// <param name="message">The message to write.</param>
    private static void WriteDiagnostic(string message)
    {
        Action<string>? sink;
        lock (Sync)
            sink = DiagnosticSink;

        sink?.Invoke($"<harmony-plan> {message}");
    }
}
