using System;
using System.Collections.Generic;
using System.Reflection;

namespace HarmonyLib;

/// <summary>A single runtime patch request discovered from attributes or a manual <c>Harmony.Patch</c> call.</summary>
/// <param name="Target">The formatted target member (<c>Namespace.Type::Method(ParamTypes)</c>).</param>
/// <param name="Kind">The patch kind (<c>prefix</c>, <c>postfix</c>, <c>transpiler</c> or <c>finalizer</c>).</param>
/// <param name="PatchMethod">The formatted patch method (<c>Declaring.Type:Method</c>), if known.</param>
/// <param name="Category">The patch category, if any.</param>
internal readonly record struct HarmonyPatchRequest(string Target, string Kind, string? PatchMethod, string? Category);

/// <summary>Routes runtime Harmony patch requests to the bridge and formats diagnostics.</summary>
internal static class HarmonyRuntimePatcher
{
    /// <summary>The bridge kind name for prefix patches.</summary>
    internal const string KindPrefix = "prefix";

    /// <summary>The bridge kind name for postfix patches.</summary>
    internal const string KindPostfix = "postfix";

    /// <summary>The bridge kind name for transpiler patches.</summary>
    internal const string KindTranspiler = "transpiler";

    /// <summary>The bridge kind name for finalizer patches.</summary>
    internal const string KindFinalizer = "finalizer";

    /// <summary>Check a patch request, log the outcome and return it without applying any runtime patch.</summary>
    /// <param name="owner">The Harmony owner ID.</param>
    /// <param name="request">The patch request.</param>
    /// <param name="operation">The Harmony operation name for diagnostics (for example <c>PatchAll</c> or <c>Patch</c>).</param>
    /// <returns>The outcome code returned by the bridge or reflection fallback.</returns>
    internal static int HandlePatch(string owner, HarmonyPatchRequest request, string operation)
    {
        string target = string.IsNullOrWhiteSpace(request.Target) ? "<unknown>" : request.Target;
        string patchMethod = request.PatchMethod ?? "<unknown>";
        int outcome = HarmonyRuntimeBridge.CheckPatchCore(owner, request.Target, request.Kind, request.PatchMethod, out _);

        if (outcome == HarmonyRuntimePatchOutcome.AlreadyApplied)
        {
            HarmonyRuntimeBridge.Report($"<harmony> [{owner}] {operation}: {request.Kind} {patchMethod} on {target} is already applied offline; skipped runtime patch.");
            return outcome;
        }

        HarmonyRuntimeBridge.Report($"<harmony> [{owner}] {operation}: runtime Harmony patch is not supported in this no-JIT build ({HarmonyRuntimePatchOutcome.Describe(outcome)}); {request.Kind} {patchMethod} on {target} was not applied.");
        return outcome;
    }

    /// <summary>Check a manual patch request built from a target method and a patch description.</summary>
    /// <param name="owner">The Harmony owner ID.</param>
    /// <param name="original">The target method or constructor.</param>
    /// <param name="kind">The bridge kind name.</param>
    /// <param name="patch">The patch description, if any.</param>
    /// <param name="operation">The Harmony operation name for diagnostics.</param>
    /// <returns>The outcome code returned by the bridge or reflection fallback.</returns>
    internal static int HandleManualPatch(string owner, MethodBase original, string kind, HarmonyMethod? patch, string operation)
    {
        string target = HarmonyTargetFormatter.FormatMethod(original);
        MethodInfo? patchMethod = HarmonyTargetFormatter.ResolvePatchMethod(patch);
        string? patchMethodText = patchMethod is not null ? HarmonyTargetFormatter.FormatPatchMethod(patchMethod) : null;
        return HandlePatch(owner, new HarmonyPatchRequest(target, kind, patchMethodText, patch?.category), operation);
    }

    /// <summary>Log that a runtime unpatch operation is unsupported and ignore it.</summary>
    /// <param name="owner">The Harmony owner ID.</param>
    /// <param name="operation">The Harmony operation name (for example <c>UnpatchAll</c>).</param>
    /// <param name="detail">Additional context (for example the target method and patch kind).</param>
    internal static void HandleUnpatch(string owner, string operation, string detail)
    {
        HarmonyRuntimeBridge.Report($"<harmony> [{owner}] {operation}: runtime unpatching is not supported in this no-JIT build ({detail}); patches are applied offline and cannot be removed at runtime.");
    }

    /// <summary>Log that a runtime Harmony feature is unsupported and ignore it.</summary>
    /// <param name="owner">The Harmony owner ID.</param>
    /// <param name="operation">The Harmony operation name (for example <c>PatchCategory</c>).</param>
    /// <param name="reason">The reason or additional context.</param>
    internal static void HandleUnsupported(string owner, string operation, string reason)
    {
        HarmonyRuntimeBridge.Report($"<harmony> [{owner}] {operation}: {reason}");
    }
}

/// <summary>Formats target methods and patch methods into the same shape as <c>HarmonyPatchPlanEntry</c> targets.</summary>
internal static class HarmonyTargetFormatter
{
    /// <summary>Format a method or constructor as <c>Namespace.Type::Method(ParamType1,ParamType2)</c>.</summary>
    /// <param name="method">The method or constructor.</param>
    /// <returns>The formatted target string.</returns>
    internal static string FormatMethod(MethodBase method)
    {
        Type? declaringType = method.DeclaringType;
        string typeName = declaringType?.FullName ?? "<global>";
        ParameterInfo[] parameters = method.GetParameters();
        string[] parameterTypes = new string[parameters.Length];
        for (int i = 0; i < parameters.Length; i++)
        {
            parameterTypes[i] = FormatType(parameters[i].ParameterType);
        }
        return $"{typeName}::{method.Name}({string.Join(",", parameterTypes)})";
    }

    /// <summary>
    /// Format a type using the same canonical Cecil-style names as the offline patch plan
    /// (<c>System.Nullable`1&lt;System.Int32&gt;</c>, nested <c>+</c>, byref <c>&amp;</c>, arrays <c>[]</c>).
    /// Reflection <see cref="Type.FullName"/> for constructed generics is assembly-qualified and does not match the plan.
    /// </summary>
    /// <param name="type">The type to format.</param>
    /// <returns>The canonical type name.</returns>
    internal static string FormatType(Type type)
    {
        if (type.IsByRef)
            return FormatType(type.GetElementType()!) + "&";
        if (type.IsPointer)
            return FormatType(type.GetElementType()!) + "*";
        if (type.IsArray)
        {
            Type element = type.GetElementType()!;
            int rank = type.GetArrayRank();
            return FormatType(element) + (rank == 1 ? "[]" : "[" + new string(',', rank - 1) + "]");
        }
        if (type.IsGenericParameter)
            return type.Name;
        if (type.IsGenericType && !type.IsGenericTypeDefinition)
        {
            string name = type.GetGenericTypeDefinition().FullName ?? type.Name;
            int tick = name.IndexOf('`');
            if (tick >= 0)
                name = name[..tick];
            Type[] arguments = type.GetGenericArguments();
            string[] formattedArguments = new string[arguments.Length];
            for (int i = 0; i < arguments.Length; i++)
                formattedArguments[i] = FormatType(arguments[i]);
            return $"{name}<{string.Join(",", formattedArguments)}>";
        }
        return type.FullName ?? type.Name;
    }

    /// <summary>Format a patch method as <c>Declaring.Type:Method</c>.</summary>
    /// <param name="method">The patch method.</param>
    /// <returns>The formatted patch method string.</returns>
    internal static string FormatPatchMethod(MethodInfo method)
    {
        return $"{method.DeclaringType?.FullName ?? "<global>"}:{method.Name}";
    }

    /// <summary>Resolve a patch method from a <see cref="HarmonyMethod"/> description.</summary>
    /// <param name="harmonyMethod">The patch description.</param>
    /// <returns>The patch method, or <c>null</c> if it cannot be resolved.</returns>
    internal static MethodInfo? ResolvePatchMethod(HarmonyMethod? harmonyMethod)
    {
        if (harmonyMethod is null)
            return null;
        if (harmonyMethod.method is not null)
            return harmonyMethod.method;
        if (harmonyMethod.declaringType is null || string.IsNullOrEmpty(harmonyMethod.methodName))
            return null;

        try
        {
            return AccessTools.Method(harmonyMethod.declaringType, harmonyMethod.methodName, harmonyMethod.argumentTypes);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Describe the target member specified by merged Harmony patch attributes.</summary>
    /// <param name="info">The merged attribute data.</param>
    /// <returns>The formatted target string, or <c>null</c> if no declaring type is known.</returns>
    internal static string? DescribeTarget(HarmonyMethod info)
    {
        Type? declaringType = info.declaringType;
        if (declaringType is null)
            return null;

        MethodType methodType = info.methodType ?? MethodType.Normal;
        string? methodName = info.methodName;
        Type[]? argumentTypes = info.argumentTypes;
        MethodBase? resolved = null;

        try
        {
            switch (methodType)
            {
                case MethodType.Normal:
                    if (!string.IsNullOrEmpty(methodName))
                        resolved = AccessTools.Method(declaringType, methodName, argumentTypes);
                    break;

                case MethodType.Getter:
                    if (!string.IsNullOrEmpty(methodName))
                        resolved = AccessTools.PropertyGetter(declaringType, methodName);
                    break;

                case MethodType.Setter:
                    if (!string.IsNullOrEmpty(methodName))
                        resolved = AccessTools.PropertySetter(declaringType, methodName);
                    break;

                case MethodType.Constructor:
                    resolved = AccessTools.Constructor(declaringType, argumentTypes);
                    break;

                case MethodType.StaticConstructor:
                    resolved = AccessTools.DeclaredConstructor(declaringType, Type.EmptyTypes, searchForStatic: true);
                    break;

                case MethodType.Enumerator:
                    // The enumerator's MoveNext lives on a compiler-generated nested state machine type;
                    // the no-JIT facade doesn't read IL to find it, so the fallback string below is used.
                    break;
            }
        }
        catch (Exception)
        {
            resolved = null;
        }

        if (resolved is not null)
            return FormatMethod(resolved);

        string fallbackName = methodName ?? methodType switch
        {
            MethodType.Constructor => ".ctor",
            MethodType.StaticConstructor => ".cctor",
            _ => "<unknown>"
        };
        if (methodType == MethodType.Getter && !string.IsNullOrEmpty(methodName))
            fallbackName = "get_" + methodName;
        else if (methodType == MethodType.Setter && !string.IsNullOrEmpty(methodName))
            fallbackName = "set_" + methodName;

        return $"{declaringType.FullName}::{fallbackName}({FormatParameterTypes(argumentTypes)})";
    }

    /// <summary>Format argument type full names as a comma-separated parameter list.</summary>
    /// <param name="argumentTypes">The argument types, if known.</param>
    /// <returns>The formatted list (empty for <c>null</c>).</returns>
    private static string FormatParameterTypes(Type[]? argumentTypes)
    {
        if (argumentTypes is null || argumentTypes.Length == 0)
            return "";

        string[] names = new string[argumentTypes.Length];
        for (int i = 0; i < argumentTypes.Length; i++)
        {
            Type? type = argumentTypes[i];
            names[i] = type is not null ? HarmonyTargetFormatter.FormatType(type) : "null";
        }
        return string.Join(",", names);
    }
}

/// <summary>Discovers Harmony attribute patch classes at runtime using reflection only.</summary>
internal static class HarmonyPatchDiscovery
{
    /// <summary>The binding flags used to enumerate patch methods.</summary>
    private const BindingFlags MethodFlags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;

    /// <summary>Discover all attribute patch methods in an assembly, optionally filtered by category.</summary>
    /// <param name="assembly">The assembly to scan.</param>
    /// <param name="categoryFilter">Only include patch classes whose category equals this value, or <c>null</c> for all.</param>
    /// <param name="uncategorizedOnly">Only include patch classes without a category.</param>
    /// <returns>The discovered patch requests.</returns>
    internal static List<HarmonyPatchRequest> DiscoverAssembly(Assembly assembly, string? categoryFilter, bool uncategorizedOnly)
    {
        List<HarmonyPatchRequest> requests = new();
        foreach (Type type in AccessTools.GetTypesFromAssembly(assembly))
            CollectFromType(type, categoryFilter, uncategorizedOnly, requests);
        return requests;
    }

    /// <summary>Discover all attribute patch methods in a single type.</summary>
    /// <param name="type">The type to scan.</param>
    /// <returns>The discovered patch requests.</returns>
    internal static List<HarmonyPatchRequest> DiscoverType(Type type)
    {
        List<HarmonyPatchRequest> requests = new();
        CollectFromType(type, categoryFilter: null, uncategorizedOnly: false, requests);
        return requests;
    }

    /// <summary>Collect the patch requests declared by one type.</summary>
    /// <param name="type">The type to scan.</param>
    /// <param name="categoryFilter">Only include patch classes whose category equals this value, or <c>null</c> for all.</param>
    /// <param name="uncategorizedOnly">Only include patch classes without a category.</param>
    /// <param name="requests">The list which receives the discovered requests.</param>
    private static void CollectFromType(Type type, string? categoryFilter, bool uncategorizedOnly, List<HarmonyPatchRequest> requests)
    {
        try
        {
            if (type.IsGenericTypeDefinition)
                return;

            HarmonyMethod classInfo;
            bool hasClassPatchAttribute;
            try
            {
                List<HarmonyMethod> classInfos = HarmonyMethodExtensions.GetFromType(type);
                if (classInfos.Count == 0)
                    return; // only classes with Harmony annotations are patch classes (same rule as Harmony's PatchClassProcessor)
                classInfo = HarmonyMethod.Merge(classInfos);
                hasClassPatchAttribute = type.IsDefined(typeof(HarmonyPatch), inherit: false);
            }
            catch (Exception)
            {
                return;
            }

            string? category = classInfo.category;
            if (categoryFilter is not null && !string.Equals(category, categoryFilter, StringComparison.Ordinal))
                return;
            if (uncategorizedOnly && !string.IsNullOrEmpty(category))
                return;

            foreach (MethodInfo method in type.GetMethods(MethodFlags))
            {
                string? kind = GetPatchKind(method);
                if (kind is null)
                    continue;
                if (!hasClassPatchAttribute && !method.IsDefined(typeof(HarmonyPatch), inherit: true))
                    continue;

                HarmonyMethod merged;
                try
                {
                    List<HarmonyMethod> methodInfos = HarmonyMethodExtensions.GetFromMethod(method);
                    List<HarmonyMethod> allInfos = new(methodInfos.Count + 1) { classInfo };
                    allInfos.AddRange(methodInfos);
                    merged = HarmonyMethod.Merge(allInfos);
                }
                catch (Exception)
                {
                    merged = classInfo;
                }

                string target = HarmonyTargetFormatter.DescribeTarget(merged)
                    ?? $"<unresolved>:{type.FullName}:{method.Name}";
                requests.Add(new HarmonyPatchRequest(target, kind, HarmonyTargetFormatter.FormatPatchMethod(method), merged.category ?? category));
            }
        }
        catch (Exception)
        {
            // malformed metadata in one type must not abort PatchAll
        }
    }

    /// <summary>Determine the patch role of a method from attributes or the Harmony naming convention.</summary>
    /// <param name="method">The method to inspect.</param>
    /// <returns>The patch kind, or <c>null</c> if the method is not a patch method.</returns>
    private static string? GetPatchKind(MethodInfo method)
    {
        if (method.IsDefined(typeof(HarmonyPrefix), inherit: true))
            return HarmonyRuntimePatcher.KindPrefix;
        if (method.IsDefined(typeof(HarmonyPostfix), inherit: true))
            return HarmonyRuntimePatcher.KindPostfix;
        if (method.IsDefined(typeof(HarmonyTranspiler), inherit: true))
            return HarmonyRuntimePatcher.KindTranspiler;
        if (method.IsDefined(typeof(HarmonyFinalizer), inherit: true))
            return HarmonyRuntimePatcher.KindFinalizer;

        // metadata/factory methods are not patches even if a role attribute is missing
        if (method.IsDefined(typeof(HarmonyPrepare), inherit: true)
            || method.IsDefined(typeof(HarmonyCleanup), inherit: true)
            || method.IsDefined(typeof(HarmonyTargetMethod), inherit: true)
            || method.IsDefined(typeof(HarmonyTargetMethods), inherit: true))
            return null;

        return method.Name switch
        {
            "Prefix" => HarmonyRuntimePatcher.KindPrefix,
            "Postfix" => HarmonyRuntimePatcher.KindPostfix,
            "Transpiler" => HarmonyRuntimePatcher.KindTranspiler,
            "Finalizer" => HarmonyRuntimePatcher.KindFinalizer,
            _ => null
        };
    }
}
