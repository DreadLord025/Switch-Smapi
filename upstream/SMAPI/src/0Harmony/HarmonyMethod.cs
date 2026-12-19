using System;
using System.Collections.Generic;
using System.Reflection;

namespace HarmonyLib;

/// <summary>A wrapper around a patch method (for example a prefix, postfix, transpiler or finalizer).</summary>
/// <remarks>
/// This type is data-only in the no-JIT facade. The public fields mirror the real Harmony 2.2.2/2.3.x layout
/// so precompiled mods keep their binary references.
/// </remarks>
public class HarmonyMethod
{
    /// <summary>The patch method, if known.</summary>
    public MethodInfo? method;

    /// <summary>The patch category, if any (Harmony 2.3+).</summary>
    public string? category;

    /// <summary>The class/type declaring the patch method.</summary>
    public Type? declaringType;

    /// <summary>The name of the patch method.</summary>
    public string? methodName;

    /// <summary>The method kind of the target member, if any.</summary>
    public MethodType? methodType;

    /// <summary>The argument types used to select a target member overload.</summary>
    public Type[]? argumentTypes;

    /// <summary>The patch priority (see <see cref="Priority"/>); <c>-1</c> means default.</summary>
    public int priority = -1;

    /// <summary>The Harmony owner IDs this patch must run before.</summary>
    public string[]? before;

    /// <summary>The Harmony owner IDs this patch must run after.</summary>
    public string[]? after;

    /// <summary>The reverse patch type, if any.</summary>
    public HarmonyReversePatchType? reversePatchType;

    /// <summary>Whether debug output is enabled for this patch.</summary>
    public bool? debug;

    /// <summary>Whether a <see cref="HarmonyDelegate"/> uses static (<see cref="MethodDispatchType.Call"/>) dispatch.</summary>
    public bool nonVirtualDelegate;

    /// <summary>Create an empty patch description.</summary>
    public HarmonyMethod()
    {
    }

    /// <summary>Create a copy of an existing patch description.</summary>
    /// <param name="original">The patch description to copy.</param>
    /// <exception cref="ArgumentNullException">The <paramref name="original"/> is <c>null</c>.</exception>
    public HarmonyMethod(HarmonyMethod original)
    {
        ArgumentNullException.ThrowIfNull(original);
        this.method = original.method;
        original.CopyTo(this);
    }

    /// <summary>Create a patch description from the given patch method and its Harmony annotations.</summary>
    /// <param name="method">The patch method.</param>
    /// <exception cref="ArgumentNullException">The <paramref name="method"/> is <c>null</c>.</exception>
    public HarmonyMethod(MethodInfo method)
    {
        ArgumentNullException.ThrowIfNull(method);
        this.ImportMethod(method);
    }

    /// <summary>Create a patch description from a delegate.</summary>
    /// <param name="delegate">The patch delegate.</param>
    /// <exception cref="ArgumentNullException">The <paramref name="delegate"/> is <c>null</c>.</exception>
    public HarmonyMethod(Delegate @delegate)
        : this(@delegate?.Method ?? throw new ArgumentNullException(nameof(@delegate)))
    {
    }

    /// <summary>Create a patch description from the given patch method with explicit ordering settings.</summary>
    /// <param name="method">The patch method.</param>
    /// <param name="priority">The patch priority, or <c>-1</c> for the default.</param>
    /// <param name="before">The Harmony owner IDs this patch must run before.</param>
    /// <param name="after">The Harmony owner IDs this patch must run after.</param>
    /// <param name="debug">Whether to enable debug output.</param>
    /// <exception cref="ArgumentNullException">The <paramref name="method"/> is <c>null</c>.</exception>
    public HarmonyMethod(MethodInfo method, int priority = -1, string[]? before = null, string[]? after = null, bool? debug = null)
    {
        ArgumentNullException.ThrowIfNull(method);
        this.ImportMethod(method);
        this.priority = priority;
        this.before = before;
        this.after = after;
        this.debug = debug;
    }

    /// <summary>Create a patch description from a delegate with explicit ordering settings.</summary>
    /// <param name="delegate">The patch delegate.</param>
    /// <param name="priority">The patch priority, or <c>-1</c> for the default.</param>
    /// <param name="before">The Harmony owner IDs this patch must run before.</param>
    /// <param name="after">The Harmony owner IDs this patch must run after.</param>
    /// <param name="debug">Whether to enable debug output.</param>
    /// <exception cref="ArgumentNullException">The <paramref name="delegate"/> is <c>null</c>.</exception>
    public HarmonyMethod(Delegate @delegate, int priority = -1, string[]? before = null, string[]? after = null, bool? debug = null)
        : this(@delegate?.Method ?? throw new ArgumentNullException(nameof(@delegate)), priority, before, after, debug)
    {
    }

    /// <summary>Create a patch description by looking up a method on a type.</summary>
    /// <param name="methodType">The type that declares the patch method.</param>
    /// <param name="methodName">The patch method name.</param>
    /// <param name="argumentTypes">The optional patch method argument types (for overloads).</param>
    /// <exception cref="ArgumentException">No matching method could be found.</exception>
    public HarmonyMethod(Type methodType, string methodName, Type[]? argumentTypes = null)
    {
        MethodInfo? methodInfo = AccessTools.Method(methodType, methodName, argumentTypes);
        if (methodInfo is null)
            throw new ArgumentException($"Cannot not find method for type {methodType} and name {methodName} and parameters {HarmonyMethodExtensions.Describe(argumentTypes)}");
        this.ImportMethod(methodInfo);
    }

    /// <summary>Convert a patch method into a <see cref="HarmonyMethod"/>.</summary>
    /// <param name="method">The patch method.</param>
    public static implicit operator HarmonyMethod?(MethodInfo? method)
    {
        return method is null ? null : new HarmonyMethod(method);
    }

    /// <summary>Convert a patch delegate into a <see cref="HarmonyMethod"/>.</summary>
    /// <param name="delegate">The patch delegate.</param>
    public static implicit operator HarmonyMethod?(Delegate? @delegate)
    {
        return @delegate is null ? null : new HarmonyMethod(@delegate);
    }

    /// <summary>Get the names of all public instance data fields of <see cref="HarmonyMethod"/> except <c>method</c>.</summary>
    /// <returns>The field names in declaration order.</returns>
    public static List<string> HarmonyFields()
    {
        return HarmonyMethodExtensions.HarmonyFieldNames();
    }

    /// <summary>Merge annotation data from a list of patch descriptions; later non-null fields override earlier ones.</summary>
    /// <param name="attributes">The patch descriptions to merge, in order.</param>
    /// <returns>The merged patch description.</returns>
    public static HarmonyMethod Merge(List<HarmonyMethod>? attributes)
    {
        HarmonyMethod result = new();
        if (attributes is null)
            return result;

        foreach (HarmonyMethod attribute in attributes)
        {
            if (attribute is null)
                continue;

            foreach ((string name, FieldInfo field) in HarmonyMethodExtensions.HarmonyFieldInfos())
            {
                object? value = field.GetValue(attribute);
                if (value is not null && (name != "priority" || (int)value != -1))
                    field.SetValue(result, value);
            }
        }

        return result;
    }

    /// <summary>Get a readable representation of the patch description.</summary>
    /// <returns>The description string.</returns>
    public override string ToString()
    {
        List<string> parts = new();
        foreach ((string name, FieldInfo field) in HarmonyMethodExtensions.HarmonyFieldInfos())
            parts.Add($"{name}={field.GetValue(this)}");
        return "HarmonyMethod[" + string.Join(", ", parts) + "]";
    }

    /// <summary>Import the given method and merge any Harmony annotations declared on it.</summary>
    /// <param name="theMethod">The patch method.</param>
    private void ImportMethod(MethodInfo theMethod)
    {
        this.method = theMethod;
        List<HarmonyMethod> fromMethod = HarmonyMethodExtensions.GetFromMethod(theMethod);
        if (fromMethod.Count > 0)
            Merge(fromMethod).CopyTo(this);
    }
}

/// <summary>Extension helpers to copy, clone and merge <see cref="HarmonyMethod"/> data.</summary>
public static class HarmonyMethodExtensions
{
    /// <summary>All public instance fields of <see cref="HarmonyMethod"/> except <c>method</c>, in declaration order.</summary>
    private static readonly (string Name, FieldInfo Field)[] HarmonyFieldsCache = BuildHarmonyFields();

    /// <summary>Copy all non-null annotation fields from one patch description to another.</summary>
    /// <param name="from">The source patch description.</param>
    /// <param name="to">The destination patch description.</param>
    public static void CopyTo(this HarmonyMethod from, HarmonyMethod to)
    {
        if (from is null || to is null)
            return;

        foreach ((string _, FieldInfo field) in HarmonyFieldsCache)
        {
            object? value = field.GetValue(from);
            if (value is not null)
                field.SetValue(to, value);
        }
    }

    /// <summary>Clone a patch description.</summary>
    /// <param name="original">The patch description to clone.</param>
    /// <returns>The copied patch description.</returns>
    public static HarmonyMethod Clone(this HarmonyMethod original)
    {
        HarmonyMethod clone = new();
        original.CopyTo(clone);
        return clone;
    }

    /// <summary>Merge two patch descriptions; non-null fields of <paramref name="detail"/> override <paramref name="master"/>.</summary>
    /// <param name="master">The base patch description.</param>
    /// <param name="detail">The overriding patch description.</param>
    /// <returns>The merged patch description.</returns>
    public static HarmonyMethod Merge(this HarmonyMethod master, HarmonyMethod detail)
    {
        if (detail is null)
            return master;

        HarmonyMethod result = master.Clone();
        foreach ((string name, FieldInfo field) in HarmonyFieldsCache)
        {
            object? value = field.GetValue(detail);
            if (value is not null && (name != "priority" || (int)value != -1))
                field.SetValue(result, value);
        }
        return result;
    }

    /// <summary>Get all Harmony annotation data declared on a type.</summary>
    /// <param name="type">The type to inspect.</param>
    /// <returns>The patch descriptions found, in attribute order.</returns>
    public static List<HarmonyMethod> GetFromType(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);

        List<HarmonyMethod> result = new();
        foreach (object attribute in type.GetCustomAttributes(inherit: true))
        {
            HarmonyMethod? info = GetHarmonyMethodInfo(attribute);
            if (info is not null)
                result.Add(info);
        }
        return result;
    }

    /// <summary>Get the merged Harmony annotation data declared on a type.</summary>
    /// <param name="type">The type to inspect.</param>
    /// <returns>The merged patch description.</returns>
    public static HarmonyMethod GetMergedFromType(Type type)
    {
        return HarmonyMethod.Merge(GetFromType(type));
    }

    /// <summary>Get all Harmony annotation data declared on a method or constructor.</summary>
    /// <param name="method">The method to inspect.</param>
    /// <returns>The patch descriptions found, in attribute order.</returns>
    public static List<HarmonyMethod> GetFromMethod(MethodBase method)
    {
        ArgumentNullException.ThrowIfNull(method);

        List<HarmonyMethod> result = new();
        foreach (object attribute in method.GetCustomAttributes(inherit: true))
        {
            HarmonyMethod? info = GetHarmonyMethodInfo(attribute);
            if (info is not null)
                result.Add(info);
        }
        return result;
    }

    /// <summary>Get the merged Harmony annotation data declared on a method or constructor.</summary>
    /// <param name="method">The method to inspect.</param>
    /// <returns>The merged patch description.</returns>
    public static HarmonyMethod GetMergedFromMethod(MethodBase method)
    {
        return HarmonyMethod.Merge(GetFromMethod(method));
    }

    /// <summary>Get the cached field list used by <see cref="HarmonyMethod"/> helpers.</summary>
    /// <returns>The field names and metadata in declaration order.</returns>
    internal static (string Name, FieldInfo Field)[] HarmonyFieldInfos()
    {
        return HarmonyFieldsCache;
    }

    /// <summary>Get a new list of the cached annotation field names.</summary>
    /// <returns>The field names in declaration order.</returns>
    internal static List<string> HarmonyFieldNames()
    {
        List<string> names = new(HarmonyFieldsCache.Length);
        foreach ((string name, FieldInfo _) in HarmonyFieldsCache)
            names.Add(name);
        return names;
    }

    /// <summary>Format an argument type array for diagnostics.</summary>
    /// <param name="types">The types to format.</param>
    /// <returns>The formatted list.</returns>
    internal static string Describe(Type[]? types)
    {
        if (types is null)
            return "undefined";

        List<string> names = new(types.Length);
        foreach (Type? type in types)
            names.Add(type?.FullName ?? "null");
        return "[" + string.Join(", ", names) + "]";
    }

    /// <summary>Read the <c>info</c> field from a Harmony attribute instance.</summary>
    /// <param name="attribute">The attribute instance.</param>
    /// <returns>A copy of the patch description, or <c>null</c> if the attribute has no Harmony info field.</returns>
    private static HarmonyMethod? GetHarmonyMethodInfo(object attribute)
    {
        FieldInfo? field = attribute.GetType().GetField("info", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        if (field is null || field.FieldType != typeof(HarmonyMethod))
            return null;

        return (field.GetValue(attribute) as HarmonyMethod)?.Clone();
    }

    /// <summary>Build the cached annotation field table.</summary>
    /// <returns>The fields of <see cref="HarmonyMethod"/> except <c>method</c>.</returns>
    private static (string Name, FieldInfo Field)[] BuildHarmonyFields()
    {
        FieldInfo[] fields = typeof(HarmonyMethod).GetFields(BindingFlags.Instance | BindingFlags.Public);
        List<(string Name, FieldInfo Field)> result = new(fields.Length);
        foreach (FieldInfo field in fields)
        {
            if (field.Name != "method")
                result.Add((field.Name, field));
        }
        return result.ToArray();
    }
}
