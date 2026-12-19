using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Reflection;

namespace HarmonyLib;

/// <summary>A serializable description of one Harmony patch. Data-only in the no-JIT facade.</summary>
[Serializable]
public class Patch : IComparable
{
    /// <summary>The zero-based index of the patch.</summary>
    public readonly int index;

    /// <summary>The owner (Harmony ID) of the patch.</summary>
    public readonly string owner;

    /// <summary>The patch priority (see <see cref="Priority"/>).</summary>
    public readonly int priority;

    /// <summary>The Harmony owner IDs this patch must run before.</summary>
    public readonly string[] before;

    /// <summary>The Harmony owner IDs this patch must run after.</summary>
    public readonly string[] after;

    /// <summary>Whether debug output is enabled for this patch.</summary>
    public readonly bool debug;

    /// <summary>Create a patch description from a patch method.</summary>
    /// <param name="patch">The patch method.</param>
    /// <param name="index">The zero-based index.</param>
    /// <param name="owner">The Harmony owner ID.</param>
    /// <param name="priority">The priority, or <c>-1</c> for <see cref="Priority.Normal"/>.</param>
    /// <param name="before">The Harmony owner IDs this patch must run before.</param>
    /// <param name="after">The Harmony owner IDs this patch must run after.</param>
    /// <param name="debug">Whether debug output is enabled.</param>
    /// <exception cref="ArgumentNullException">The <paramref name="patch"/> is <c>null</c>.</exception>
    public Patch(MethodInfo patch, int index, string owner, int priority, string[]? before, string[]? after, bool debug)
    {
        ArgumentNullException.ThrowIfNull(patch);

        this.index = index;
        this.owner = owner;
        this.priority = priority == -1 ? Priority.Normal : priority;
        this.before = before ?? Array.Empty<string>();
        this.after = after ?? Array.Empty<string>();
        this.debug = debug;
        this.PatchMethod = patch;
    }

    /// <summary>Create a patch description from a <see cref="HarmonyMethod"/>.</summary>
    /// <param name="method">The patch description.</param>
    /// <param name="index">The zero-based index.</param>
    /// <param name="owner">The Harmony owner ID.</param>
    /// <exception cref="ArgumentNullException">The <paramref name="method"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">The patch description has no patch method.</exception>
    public Patch(HarmonyMethod method, int index, string owner)
        : this(
            method?.method ?? throw new ArgumentException("HarmonyMethod has no patch method.", nameof(method)),
            index,
            owner,
            method.priority,
            method.before,
            method.after,
            method.debug == true)
    {
    }

    /// <summary>The patch method.</summary>
    public MethodInfo? PatchMethod { get; set; }

    /// <summary>Get the patch method for a target (identical to <see cref="PatchMethod"/> in the facade).</summary>
    /// <param name="original">The original method or constructor.</param>
    /// <returns>The patch method.</returns>
    public MethodInfo? GetMethod(MethodBase original)
    {
        return this.PatchMethod;
    }

    /// <summary>Determine whether two patches wrap the same patch method.</summary>
    /// <param name="obj">The other object.</param>
    /// <returns><c>true</c> if both are patches with the same patch method.</returns>
    public override bool Equals(object? obj)
    {
        return obj is Patch other && this.PatchMethod == other.PatchMethod;
    }

    /// <summary>Compare patches by priority (higher priority first), then by index.</summary>
    /// <param name="obj">The other patch.</param>
    /// <returns>A negative value, zero or a positive value defining the sort order.</returns>
    /// <exception cref="ArgumentException">The <paramref name="obj"/> is not a <see cref="Patch"/>.</exception>
    public int CompareTo(object? obj)
    {
        if (obj is not Patch other)
            throw new ArgumentException("Object is not a Patch.", nameof(obj));

        int priorityOrder = other.priority.CompareTo(this.priority);
        return priorityOrder != 0 ? priorityOrder : this.index.CompareTo(other.index);
    }

    /// <summary>Get a hash code for the patch method.</summary>
    /// <returns>The hash code.</returns>
    public override int GetHashCode()
    {
        return this.PatchMethod?.GetHashCode() ?? 0;
    }
}

/// <summary>The patches applied to one method. Always empty in the no-JIT facade.</summary>
public class Patches
{
    /// <summary>The prefix patches.</summary>
    public readonly ReadOnlyCollection<Patch> Prefixes;

    /// <summary>The postfix patches.</summary>
    public readonly ReadOnlyCollection<Patch> Postfixes;

    /// <summary>The transpiler patches.</summary>
    public readonly ReadOnlyCollection<Patch> Transpilers;

    /// <summary>The finalizer patches.</summary>
    public readonly ReadOnlyCollection<Patch> Finalizers;

    /// <summary>Create an empty patch set.</summary>
    public Patches()
        : this(Array.Empty<Patch>(), Array.Empty<Patch>(), Array.Empty<Patch>(), Array.Empty<Patch>())
    {
    }

    /// <summary>Create a patch set from the given patch arrays.</summary>
    /// <param name="prefixes">The prefix patches.</param>
    /// <param name="postfixes">The postfix patches.</param>
    /// <param name="transpilers">The transpiler patches.</param>
    /// <param name="finalizers">The finalizer patches.</param>
    public Patches(Patch[]? prefixes, Patch[]? postfixes, Patch[]? transpilers, Patch[]? finalizers)
    {
        this.Prefixes = Array.AsReadOnly(prefixes ?? Array.Empty<Patch>());
        this.Postfixes = Array.AsReadOnly(postfixes ?? Array.Empty<Patch>());
        this.Transpilers = Array.AsReadOnly(transpilers ?? Array.Empty<Patch>());
        this.Finalizers = Array.AsReadOnly(finalizers ?? Array.Empty<Patch>());
    }

    /// <summary>The distinct Harmony owner IDs present in this patch set.</summary>
    public ReadOnlyCollection<string> Owners
    {
        get
        {
            List<string> owners = new();
            HashSet<string> seen = new(StringComparer.Ordinal);
            AddOwners(this.Prefixes, owners, seen);
            AddOwners(this.Postfixes, owners, seen);
            AddOwners(this.Transpilers, owners, seen);
            AddOwners(this.Finalizers, owners, seen);
            return owners.AsReadOnly();
        }
    }

    /// <summary>A shared empty patch set.</summary>
    internal static Patches Empty { get; } = new();

    /// <summary>Add the distinct owners of the given patches to a list.</summary>
    /// <param name="patches">The patches to inspect.</param>
    /// <param name="owners">The owner list to append to.</param>
    /// <param name="seen">The set of owners already added.</param>
    private static void AddOwners(ReadOnlyCollection<Patch> patches, List<string> owners, HashSet<string> seen)
    {
        foreach (Patch patch in patches)
        {
            if (patch.owner is not null && seen.Add(patch.owner))
                owners.Add(patch.owner);
        }
    }
}

/// <summary>Collects patch methods for one target and routes them to the no-JIT bridge without applying them.</summary>
public class PatchProcessor
{
    /// <summary>The Harmony instance which requested the patch.</summary>
    private readonly Harmony instance;

    /// <summary>The target method or constructor.</summary>
    private readonly MethodBase original;

    /// <summary>The collected prefix patches.</summary>
    private readonly List<HarmonyMethod> prefixes = new();

    /// <summary>The collected postfix patches.</summary>
    private readonly List<HarmonyMethod> postfixes = new();

    /// <summary>The collected transpiler patches.</summary>
    private readonly List<HarmonyMethod> transpilers = new();

    /// <summary>The collected finalizer patches.</summary>
    private readonly List<HarmonyMethod> finalizers = new();

    /// <summary>Create a patch processor for the given target method.</summary>
    /// <param name="instance">The Harmony instance.</param>
    /// <param name="original">The target method or constructor.</param>
    /// <exception cref="ArgumentNullException">The <paramref name="instance"/> or <paramref name="original"/> is <c>null</c>.</exception>
    public PatchProcessor(Harmony instance, MethodBase original)
    {
        ArgumentNullException.ThrowIfNull(instance);
        ArgumentNullException.ThrowIfNull(original);

        this.instance = instance;
        this.original = original;
    }

    /// <summary>Add a prefix patch description.</summary>
    /// <param name="prefix">The prefix patch, or <c>null</c> to ignore.</param>
    /// <returns>This processor.</returns>
    public PatchProcessor AddPrefix(HarmonyMethod? prefix)
    {
        if (prefix is not null)
            this.prefixes.Add(prefix);
        return this;
    }

    /// <summary>Add a prefix patch method.</summary>
    /// <param name="fixMethod">The prefix method, or <c>null</c> to ignore.</param>
    /// <returns>This processor.</returns>
    public PatchProcessor AddPrefix(MethodInfo? fixMethod)
    {
        return fixMethod is null ? this : this.AddPrefix(new HarmonyMethod(fixMethod));
    }

    /// <summary>Add a postfix patch description.</summary>
    /// <param name="postfix">The postfix patch, or <c>null</c> to ignore.</param>
    /// <returns>This processor.</returns>
    public PatchProcessor AddPostfix(HarmonyMethod? postfix)
    {
        if (postfix is not null)
            this.postfixes.Add(postfix);
        return this;
    }

    /// <summary>Add a postfix patch method.</summary>
    /// <param name="fixMethod">The postfix method, or <c>null</c> to ignore.</param>
    /// <returns>This processor.</returns>
    public PatchProcessor AddPostfix(MethodInfo? fixMethod)
    {
        return fixMethod is null ? this : this.AddPostfix(new HarmonyMethod(fixMethod));
    }

    /// <summary>Add a transpiler patch description.</summary>
    /// <param name="transpiler">The transpiler patch, or <c>null</c> to ignore.</param>
    /// <returns>This processor.</returns>
    public PatchProcessor AddTranspiler(HarmonyMethod? transpiler)
    {
        if (transpiler is not null)
            this.transpilers.Add(transpiler);
        return this;
    }

    /// <summary>Add a transpiler patch method.</summary>
    /// <param name="fixMethod">The transpiler method, or <c>null</c> to ignore.</param>
    /// <returns>This processor.</returns>
    public PatchProcessor AddTranspiler(MethodInfo? fixMethod)
    {
        return fixMethod is null ? this : this.AddTranspiler(new HarmonyMethod(fixMethod));
    }

    /// <summary>Add a finalizer patch description.</summary>
    /// <param name="finalizer">The finalizer patch, or <c>null</c> to ignore.</param>
    /// <returns>This processor.</returns>
    public PatchProcessor AddFinalizer(HarmonyMethod? finalizer)
    {
        if (finalizer is not null)
            this.finalizers.Add(finalizer);
        return this;
    }

    /// <summary>Add a finalizer patch method.</summary>
    /// <param name="fixMethod">The finalizer method, or <c>null</c> to ignore.</param>
    /// <returns>This processor.</returns>
    public PatchProcessor AddFinalizer(MethodInfo? fixMethod)
    {
        return fixMethod is null ? this : this.AddFinalizer(new HarmonyMethod(fixMethod));
    }

    /// <summary>Check all collected patches against the offline plan; no runtime patch is applied.</summary>
    /// <returns>The <see cref="original"/> method when it is a <see cref="MethodInfo"/>, else <c>null</c>.</returns>
    public MethodInfo? Patch()
    {
        foreach (HarmonyMethod patch in this.prefixes)
            HarmonyRuntimePatcher.HandleManualPatch(this.instance.Id, this.original, HarmonyRuntimePatcher.KindPrefix, patch, nameof(this.Patch));
        foreach (HarmonyMethod patch in this.postfixes)
            HarmonyRuntimePatcher.HandleManualPatch(this.instance.Id, this.original, HarmonyRuntimePatcher.KindPostfix, patch, nameof(this.Patch));
        foreach (HarmonyMethod patch in this.transpilers)
            HarmonyRuntimePatcher.HandleManualPatch(this.instance.Id, this.original, HarmonyRuntimePatcher.KindTranspiler, patch, nameof(this.Patch));
        foreach (HarmonyMethod patch in this.finalizers)
            HarmonyRuntimePatcher.HandleManualPatch(this.instance.Id, this.original, HarmonyRuntimePatcher.KindFinalizer, patch, nameof(this.Patch));

        return this.original as MethodInfo;
    }

    /// <summary>Report a runtime unpatch request as unsupported; nothing is changed.</summary>
    /// <param name="type">The kind of patch to remove.</param>
    /// <param name="harmonyID">The Harmony ID to restrict unpatching to, or <c>"*"</c> for all.</param>
    /// <returns>This processor.</returns>
    public PatchProcessor Unpatch(HarmonyPatchType type, string harmonyID)
    {
        HarmonyRuntimePatcher.HandleUnpatch(this.instance.Id, nameof(this.Unpatch), $"{type} {harmonyID} on {HarmonyTargetFormatter.FormatMethod(this.original)}");
        return this;
    }

    /// <summary>Report a runtime unpatch request as unsupported; nothing is changed.</summary>
    /// <param name="patch">The patch method to remove.</param>
    /// <returns>This processor.</returns>
    public PatchProcessor Unpatch(MethodInfo? patch)
    {
        string patchText = patch is null ? "<null>" : HarmonyTargetFormatter.FormatPatchMethod(patch);
        HarmonyRuntimePatcher.HandleUnpatch(this.instance.Id, nameof(this.Unpatch), $"{patchText} on {HarmonyTargetFormatter.FormatMethod(this.original)}");
        return this;
    }

    /// <summary>Get patch information for a method. Always empty in the no-JIT facade.</summary>
    /// <param name="method">The method or constructor.</param>
    /// <returns>An empty <see cref="Patches"/> instance.</returns>
    public static Patches GetPatchInfo(MethodBase? method)
    {
        return Patches.Empty;
    }

    /// <summary>Get all methods patched at runtime. Always empty in the no-JIT facade.</summary>
    /// <returns>An empty sequence.</returns>
    public static IEnumerable<MethodBase> GetAllPatchedMethods()
    {
        return Array.Empty<MethodBase>();
    }

    /// <summary>Get Harmony version information for this facade.</summary>
    /// <param name="currentVersion">Receives the facade assembly version.</param>
    /// <returns>An empty dictionary (the facade does not track live Harmony instances).</returns>
    public static Dictionary<string, Version> VersionInfo(out Version currentVersion)
    {
        currentVersion = typeof(PatchProcessor).Assembly.GetName().Version ?? new Version(2, 2, 2, 0);
        return new Dictionary<string, Version>(StringComparer.Ordinal);
    }

    /// <summary>Sort patch methods by priority (higher first) then index.</summary>
    /// <param name="original">The target method or constructor.</param>
    /// <param name="patches">The patches to sort.</param>
    /// <returns>The sorted patch methods which have a patch method.</returns>
    public static List<MethodInfo> GetSortedPatchMethods(MethodBase original, Patch[] patches)
    {
        List<MethodInfo> result = new();
        if (patches is null)
            return result;

        Patch[] sorted = (Patch[])patches.Clone();
        Array.Sort(sorted);
        foreach (Patch patch in sorted)
        {
            if (patch?.PatchMethod is not null)
                result.Add(patch.PatchMethod);
        }
        return result;
    }
}

/// <summary>Processes an annotated patch class by checking its patches against the offline plan; no patch is applied.</summary>
public class PatchClassProcessor
{
    /// <summary>The Harmony instance which requested the patch.</summary>
    private readonly Harmony instance;

    /// <summary>The patch class.</summary>
    private readonly Type containerType;

    /// <summary>Create a processor for the given patch class.</summary>
    /// <param name="instance">The Harmony instance.</param>
    /// <param name="type">The patch class.</param>
    /// <exception cref="ArgumentNullException">The <paramref name="instance"/> or <paramref name="type"/> is <c>null</c>.</exception>
    public PatchClassProcessor(Harmony instance, Type type)
    {
        ArgumentNullException.ThrowIfNull(instance);
        ArgumentNullException.ThrowIfNull(type);

        this.instance = instance;
        this.containerType = type;
    }

    /// <summary>An optional category override for diagnostics (Harmony 2.3+).</summary>
    public string? Category { get; set; }

    /// <summary>Check all attribute patches declared by the class against the offline plan; no runtime patch is applied.</summary>
    /// <returns>An empty list (the facade doesn't create replacement methods).</returns>
    public List<MethodInfo> Patch()
    {
        List<HarmonyPatchRequest> requests = HarmonyPatchDiscovery.DiscoverType(this.containerType);
        foreach (HarmonyPatchRequest request in requests)
            HarmonyRuntimePatcher.HandlePatch(this.instance.Id, request, nameof(this.Patch));

        return new List<MethodInfo>();
    }

    /// <summary>Report a runtime class unpatch request as unsupported; nothing is changed.</summary>
    public void Unpatch()
    {
        HarmonyRuntimePatcher.HandleUnpatch(this.instance.Id, nameof(this.Unpatch), $"patchClass={this.containerType.FullName}");
    }
}

/// <summary>Creates reverse patches. Not supported by the no-JIT facade.</summary>
public class ReversePatcher
{
    /// <summary>The Harmony instance which requested the reverse patch.</summary>
    private readonly Harmony instance;

    /// <summary>The original method or constructor.</summary>
    private readonly MethodBase original;

    /// <summary>The stand-in method.</summary>
    private readonly HarmonyMethod standin;

    /// <summary>Create a reverse patcher for the given stand-in method.</summary>
    /// <param name="instance">The Harmony instance.</param>
    /// <param name="original">The original method or constructor.</param>
    /// <param name="standin">The stand-in method description.</param>
    /// <exception cref="ArgumentNullException">One of the arguments is <c>null</c>.</exception>
    public ReversePatcher(Harmony instance, MethodBase original, HarmonyMethod standin)
    {
        ArgumentNullException.ThrowIfNull(instance);
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(standin);

        this.instance = instance;
        this.original = original;
        this.standin = standin;
    }

    /// <summary>Report a reverse patch request as unsupported; nothing is generated.</summary>
    /// <param name="type">The reverse patch type.</param>
    /// <returns>Always <c>null</c>; a diagnostic is logged.</returns>
    public MethodInfo? Patch(HarmonyReversePatchType type = HarmonyReversePatchType.Original)
    {
        MethodInfo? standinMethod = HarmonyTargetFormatter.ResolvePatchMethod(this.standin);
        string standinText = standinMethod is not null ? HarmonyTargetFormatter.FormatPatchMethod(standinMethod) : "<unknown>";
        HarmonyRuntimePatcher.HandleUnsupported(this.instance.Id, nameof(this.Patch), $"reverse patching {HarmonyTargetFormatter.FormatMethod(this.original)} into {standinText} ({type}) is not supported in this no-JIT build.");
        return null;
    }
}
