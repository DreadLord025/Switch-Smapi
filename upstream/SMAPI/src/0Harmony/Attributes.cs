using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;

namespace HarmonyLib;

/// <summary>Specifies the kind of member targeted by a Harmony patch method.</summary>
public enum MethodType
{
    /// <summary>A normal method, property or constructor.</summary>
    Normal,

    /// <summary>The getter of a property.</summary>
    Getter,

    /// <summary>The setter of a property.</summary>
    Setter,

    /// <summary>An instance constructor.</summary>
    Constructor,

    /// <summary>A static constructor.</summary>
    StaticConstructor,

    /// <summary>The <c>MoveNext</c> method of an enumerator returned by the target method.</summary>
    Enumerator
}

/// <summary>Specifies a special modifier for an argument type declared in a <see cref="HarmonyPatch"/> attribute.</summary>
public enum ArgumentType
{
    /// <summary>A normal argument.</summary>
    Normal,

    /// <summary>A reference argument (<c>ref</c>).</summary>
    Ref,

    /// <summary>An output argument (<c>out</c>).</summary>
    Out,

    /// <summary>A pointer argument.</summary>
    Pointer
}

/// <summary>Specifies the kind of patch passed to unpatch methods.</summary>
public enum HarmonyPatchType
{
    /// <summary>Any patch.</summary>
    All,

    /// <summary>A prefix patch.</summary>
    Prefix,

    /// <summary>A postfix patch.</summary>
    Postfix,

    /// <summary>A transpiler patch.</summary>
    Transpiler,

    /// <summary>A finalizer patch.</summary>
    Finalizer,

    /// <summary>A reverse patch.</summary>
    ReversePatch
}

/// <summary>Specifies the kind of reverse patch.</summary>
public enum HarmonyReversePatchType
{
    /// <summary>Use the unmodified original method.</summary>
    Original,

    /// <summary>Use the original method as it currently exists, including earlier patches.</summary>
    Snapshot
}

/// <summary>Specifies how a delegate created from a <see cref="HarmonyDelegate"/> method is dispatched.</summary>
public enum MethodDispatchType
{
    /// <summary>Use virtual dispatch for virtual methods (the normal C# call behavior).</summary>
    VirtualCall,

    /// <summary>Use static dispatch regardless of whether the method is virtual.</summary>
    Call
}

/// <summary>Common Harmony priority values used to order patches on the same target method.</summary>
public static class Priority
{
    /// <summary>Runs last (lowest priority).</summary>
    public const int Last = 0;

    /// <summary>Runs very late.</summary>
    public const int VeryLow = 100;

    /// <summary>Runs late.</summary>
    public const int Low = 200;

    /// <summary>Runs slightly before <see cref="Normal"/>.</summary>
    public const int LowerThanNormal = 300;

    /// <summary>The default priority.</summary>
    public const int Normal = 400;

    /// <summary>Runs slightly after <see cref="Normal"/>.</summary>
    public const int HigherThanNormal = 500;

    /// <summary>Runs early.</summary>
    public const int High = 600;

    /// <summary>Runs very early.</summary>
    public const int VeryHigh = 700;

    /// <summary>Runs first (highest priority).</summary>
    public const int First = 800;
}

/// <summary>Wraps Harmony IL errors. The no-JIT facade never compiles IL, so it only carries a message.</summary>
[Serializable]
public class HarmonyException : Exception
{
    /// <summary>Create an empty exception.</summary>
    public HarmonyException()
    {
    }

    /// <summary>Create an exception with the given message.</summary>
    /// <param name="message">The exception message.</param>
    public HarmonyException(string message)
        : base(message)
    {
    }

    /// <summary>Create an exception with the given message and inner exception.</summary>
    /// <param name="message">The exception message.</param>
    /// <param name="innerException">The inner exception.</param>
    public HarmonyException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>Deserialization constructor.</summary>
    /// <param name="info">The serialization data.</param>
    /// <param name="context">The streaming context.</param>
    protected HarmonyException(SerializationInfo info, StreamingContext context)
        : base(info, context)
    {
    }
}

/// <summary>The base class for all Harmony annotation attributes.</summary>
public class HarmonyAttribute : Attribute
{
    /// <summary>The common patching information carried by the attribute.</summary>
    public HarmonyMethod info = new();
}

/// <summary>Declares which method, property or constructor a patch class or patch method targets.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method | AttributeTargets.Delegate, AllowMultiple = true)]
public class HarmonyPatch : HarmonyAttribute
{
    /// <summary>An empty annotation, used together with a <c>TargetMethod</c> method.</summary>
    public HarmonyPatch()
    {
    }

    /// <summary>Target any member of the given declaring type.</summary>
    /// <param name="declaringType">The declaring type to patch.</param>
    public HarmonyPatch(Type declaringType)
    {
        this.info.declaringType = declaringType;
    }

    /// <summary>Target a member of the given type selected by its argument types.</summary>
    /// <param name="declaringType">The declaring type to patch.</param>
    /// <param name="argumentTypes">The argument types of the target method or constructor.</param>
    public HarmonyPatch(Type declaringType, Type[] argumentTypes)
    {
        this.info.declaringType = declaringType;
        this.info.argumentTypes = argumentTypes;
    }

    /// <summary>Target a member with the given name on the given type.</summary>
    /// <param name="declaringType">The declaring type to patch.</param>
    /// <param name="methodName">The name of the method, property or constructor to patch.</param>
    public HarmonyPatch(Type declaringType, string methodName)
    {
        this.info.declaringType = declaringType;
        this.info.methodName = methodName;
    }

    /// <summary>Target an overload of a method with the given name on the given type.</summary>
    /// <param name="declaringType">The declaring type to patch.</param>
    /// <param name="methodName">The name of the method to patch.</param>
    /// <param name="argumentTypes">The argument types of the overload to patch.</param>
    public HarmonyPatch(Type declaringType, string methodName, params Type[] argumentTypes)
    {
        this.info.declaringType = declaringType;
        this.info.methodName = methodName;
        this.info.argumentTypes = argumentTypes;
    }

    /// <summary>Target a member with the given name and argument modifiers on the given type.</summary>
    /// <param name="declaringType">The declaring type to patch.</param>
    /// <param name="methodName">The name of the method to patch.</param>
    /// <param name="argumentTypes">The argument types of the overload to patch.</param>
    /// <param name="argumentVariations">Modifiers (<c>ref</c>, <c>out</c>, pointer) applied to the argument types.</param>
    public HarmonyPatch(Type declaringType, string methodName, Type[] argumentTypes, ArgumentType[] argumentVariations)
    {
        this.info.declaringType = declaringType;
        this.info.methodName = methodName;
        ParseSpecialArguments(argumentTypes, argumentVariations);
    }

    /// <summary>Target a special member kind (property accessor, constructor, ...) of the given type.</summary>
    /// <param name="declaringType">The declaring type to patch.</param>
    /// <param name="methodType">The kind of member to patch.</param>
    public HarmonyPatch(Type declaringType, MethodType methodType)
    {
        this.info.declaringType = declaringType;
        this.info.methodType = methodType;
    }

    /// <summary>Target a special member kind of the given type, selected by argument types.</summary>
    /// <param name="declaringType">The declaring type to patch.</param>
    /// <param name="methodType">The kind of member to patch.</param>
    /// <param name="argumentTypes">The argument types of the target constructor.</param>
    public HarmonyPatch(Type declaringType, MethodType methodType, params Type[] argumentTypes)
    {
        this.info.declaringType = declaringType;
        this.info.methodType = methodType;
        this.info.argumentTypes = argumentTypes;
    }

    /// <summary>Target a special member kind of the given type with argument modifiers.</summary>
    /// <param name="declaringType">The declaring type to patch.</param>
    /// <param name="methodType">The kind of member to patch.</param>
    /// <param name="argumentTypes">The argument types of the target constructor.</param>
    /// <param name="argumentVariations">Modifiers applied to the argument types.</param>
    public HarmonyPatch(Type declaringType, MethodType methodType, Type[] argumentTypes, ArgumentType[] argumentVariations)
    {
        this.info.declaringType = declaringType;
        this.info.methodType = methodType;
        ParseSpecialArguments(argumentTypes, argumentVariations);
    }

    /// <summary>Target a named property or member of a special kind on the given type.</summary>
    /// <param name="declaringType">The declaring type to patch.</param>
    /// <param name="methodName">The name of the property or member to patch.</param>
    /// <param name="methodType">The kind of member to patch.</param>
    public HarmonyPatch(Type declaringType, string methodName, MethodType methodType)
    {
        this.info.declaringType = declaringType;
        this.info.methodName = methodName;
        this.info.methodType = methodType;
    }

    /// <summary>Target a method by name on the type that also has the class-level <see cref="HarmonyPatch"/> attribute.</summary>
    /// <param name="methodName">The name of the method to patch.</param>
    public HarmonyPatch(string methodName)
    {
        this.info.methodName = methodName;
    }

    /// <summary>Target an overload of a method by name.</summary>
    /// <param name="methodName">The name of the method to patch.</param>
    /// <param name="argumentTypes">The argument types of the overload to patch.</param>
    public HarmonyPatch(string methodName, params Type[] argumentTypes)
    {
        this.info.methodName = methodName;
        this.info.argumentTypes = argumentTypes;
    }

    /// <summary>Target an overload of a method by name with argument modifiers.</summary>
    /// <param name="methodName">The name of the method to patch.</param>
    /// <param name="argumentTypes">The argument types of the overload to patch.</param>
    /// <param name="argumentVariations">Modifiers applied to the argument types.</param>
    public HarmonyPatch(string methodName, Type[] argumentTypes, ArgumentType[] argumentVariations)
    {
        this.info.methodName = methodName;
        ParseSpecialArguments(argumentTypes, argumentVariations);
    }

    /// <summary>Target a named property or member of a special kind.</summary>
    /// <param name="methodName">The name of the property or member to patch.</param>
    /// <param name="methodType">The kind of member to patch.</param>
    public HarmonyPatch(string methodName, MethodType methodType)
    {
        this.info.methodName = methodName;
        this.info.methodType = methodType;
    }

    /// <summary>Target a special member kind on the type given by the class-level attribute.</summary>
    /// <param name="methodType">The kind of member to patch.</param>
    public HarmonyPatch(MethodType methodType)
    {
        this.info.methodType = methodType;
    }

    /// <summary>Target a special member kind selected by argument types.</summary>
    /// <param name="methodType">The kind of member to patch.</param>
    /// <param name="argumentTypes">The argument types of the target constructor.</param>
    public HarmonyPatch(MethodType methodType, params Type[] argumentTypes)
    {
        this.info.methodType = methodType;
        this.info.argumentTypes = argumentTypes;
    }

    /// <summary>Target a special member kind selected by argument types with argument modifiers.</summary>
    /// <param name="methodType">The kind of member to patch.</param>
    /// <param name="argumentTypes">The argument types of the target constructor.</param>
    /// <param name="argumentVariations">Modifiers applied to the argument types.</param>
    public HarmonyPatch(MethodType methodType, Type[] argumentTypes, ArgumentType[] argumentVariations)
    {
        this.info.methodType = methodType;
        ParseSpecialArguments(argumentTypes, argumentVariations);
    }

    /// <summary>Target a method on the type given by the class-level attribute, selected by argument types.</summary>
    /// <param name="argumentTypes">The argument types of the overload to patch.</param>
    public HarmonyPatch(Type[] argumentTypes)
    {
        this.info.argumentTypes = argumentTypes;
    }

    /// <summary>Target a method on the type given by the class-level attribute, selected by argument types with modifiers.</summary>
    /// <param name="argumentTypes">The argument types of the overload to patch.</param>
    /// <param name="argumentVariations">Modifiers applied to the argument types.</param>
    public HarmonyPatch(Type[] argumentTypes, ArgumentType[] argumentVariations)
    {
        ParseSpecialArguments(argumentTypes, argumentVariations);
    }

    /// <summary>Target a named method on a type identified by its full name.</summary>
    /// <param name="typeName">The full name of the declaring type.</param>
    /// <param name="methodName">The name of the method to patch.</param>
    /// <param name="methodType">The kind of member to patch.</param>
    public HarmonyPatch(string typeName, string methodName, MethodType methodType = MethodType.Normal)
    {
        this.info.declaringType = AccessTools.TypeByName(typeName);
        this.info.methodName = methodName;
        this.info.methodType = methodType;
    }

    /// <summary>Convert argument types and their modifiers into the final argument type array.</summary>
    /// <param name="argumentTypes">The argument types.</param>
    /// <param name="argumentVariations">The per-argument modifiers.</param>
    private void ParseSpecialArguments(Type[] argumentTypes, ArgumentType[] argumentVariations)
    {
        if (argumentVariations is null || argumentVariations.Length == 0)
        {
            this.info.argumentTypes = argumentTypes;
            return;
        }

        if (argumentTypes.Length < argumentVariations.Length)
            throw new ArgumentException("argumentVariations contains more elements than argumentTypes", nameof(argumentVariations));

        List<Type> list = new(argumentTypes.Length);
        for (int i = 0; i < argumentTypes.Length; i++)
        {
            Type type = argumentTypes[i];
            ArgumentType variation = i < argumentVariations.Length ? argumentVariations[i] : ArgumentType.Normal;
            switch (variation)
            {
                case ArgumentType.Ref:
                case ArgumentType.Out:
                    type = type.MakeByRefType();
                    break;
                case ArgumentType.Pointer:
                    type = type.MakePointerType();
                    break;
            }
            list.Add(type);
        }

        this.info.argumentTypes = list.ToArray();
    }
}

/// <summary>Marks a method as the prefix of a Harmony patch class.</summary>
[AttributeUsage(AttributeTargets.Method)]
public class HarmonyPrefix : Attribute
{
}

/// <summary>Marks a method as the postfix of a Harmony patch class.</summary>
[AttributeUsage(AttributeTargets.Method)]
public class HarmonyPostfix : Attribute
{
}

/// <summary>Marks a method as the transpiler of a Harmony patch class.</summary>
[AttributeUsage(AttributeTargets.Method)]
public class HarmonyTranspiler : Attribute
{
}

/// <summary>Marks a method as the finalizer of a Harmony patch class.</summary>
[AttributeUsage(AttributeTargets.Method)]
public class HarmonyFinalizer : Attribute
{
}

/// <summary>Marks a method as the prepare method of a Harmony patch class.</summary>
[AttributeUsage(AttributeTargets.Method)]
public class HarmonyPrepare : Attribute
{
}

/// <summary>Marks a method as the cleanup method of a Harmony patch class.</summary>
[AttributeUsage(AttributeTargets.Method)]
public class HarmonyCleanup : Attribute
{
}

/// <summary>Marks a method as the target-method selector of a Harmony patch class.</summary>
[AttributeUsage(AttributeTargets.Method)]
public class HarmonyTargetMethod : Attribute
{
}

/// <summary>Marks a method as the multi-target selector of a Harmony patch class.</summary>
[AttributeUsage(AttributeTargets.Method)]
public class HarmonyTargetMethods : Attribute
{
}

/// <summary>Assigns a category name to a Harmony patch class.</summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false)]
public class HarmonyPatchCategory : HarmonyAttribute
{
    /// <summary>Assign the given category.</summary>
    /// <param name="category">The patch category name.</param>
    public HarmonyPatchCategory(string category)
    {
        this.info.category = category;
    }
}

/// <summary>Defines the execution priority of a Harmony patch.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public class HarmonyPriority : HarmonyAttribute
{
    /// <summary>Set the patch priority.</summary>
    /// <param name="priority">The priority (see <see cref="Priority"/>).</param>
    public HarmonyPriority(int priority)
    {
        this.info.priority = priority;
    }
}

/// <summary>Declares Harmony owner IDs that should run after this patch.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public class HarmonyBefore : HarmonyAttribute
{
    /// <summary>Set the Harmony owner IDs this patch must run before.</summary>
    /// <param name="before">The Harmony IDs of other patches.</param>
    public HarmonyBefore(params string[] before)
    {
        this.info.before = before;
    }
}

/// <summary>Declares Harmony owner IDs that should run before this patch.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public class HarmonyAfter : HarmonyAttribute
{
    /// <summary>Set the Harmony owner IDs this patch must run after.</summary>
    /// <param name="after">The Harmony IDs of other patches.</param>
    public HarmonyAfter(params string[] after)
    {
        this.info.after = after;
    }
}

/// <summary>Enables Harmony debug output for a patch.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public class HarmonyDebug : HarmonyAttribute
{
    /// <summary>Enable debug output.</summary>
    public HarmonyDebug()
    {
        this.info.debug = true;
    }
}

/// <summary>Declares the original method for a delegate generated by Harmony. Not supported by the no-JIT facade.</summary>
[AttributeUsage(AttributeTargets.Delegate, AllowMultiple = true)]
public class HarmonyDelegate : HarmonyPatch
{
    /// <summary>Target a method on the given type.</summary>
    /// <param name="declaringType">The declaring type.</param>
    public HarmonyDelegate(Type declaringType)
        : base(declaringType)
    {
    }

    /// <summary>Target a constructor selected by argument types.</summary>
    /// <param name="declaringType">The declaring type.</param>
    /// <param name="argumentTypes">The argument types.</param>
    public HarmonyDelegate(Type declaringType, Type[] argumentTypes)
        : base(declaringType, argumentTypes)
    {
    }

    /// <summary>Target a named method on the given type.</summary>
    /// <param name="declaringType">The declaring type.</param>
    /// <param name="methodName">The method name.</param>
    public HarmonyDelegate(Type declaringType, string methodName)
        : base(declaringType, methodName)
    {
    }

    /// <summary>Target an overload of a named method on the given type.</summary>
    /// <param name="declaringType">The declaring type.</param>
    /// <param name="methodName">The method name.</param>
    /// <param name="argumentTypes">The argument types.</param>
    public HarmonyDelegate(Type declaringType, string methodName, params Type[] argumentTypes)
        : base(declaringType, methodName, argumentTypes)
    {
    }

    /// <summary>Target an overload with argument modifiers.</summary>
    /// <param name="declaringType">The declaring type.</param>
    /// <param name="methodName">The method name.</param>
    /// <param name="argumentTypes">The argument types.</param>
    /// <param name="argumentVariations">The argument modifiers.</param>
    public HarmonyDelegate(Type declaringType, string methodName, Type[] argumentTypes, ArgumentType[] argumentVariations)
        : base(declaringType, methodName, argumentTypes, argumentVariations)
    {
    }

    /// <summary>Target a method on the given type with the given dispatch type.</summary>
    /// <param name="declaringType">The declaring type.</param>
    /// <param name="methodDispatchType">The dispatch type.</param>
    public HarmonyDelegate(Type declaringType, MethodDispatchType methodDispatchType)
        : base(declaringType, MethodType.Normal)
    {
        this.info.nonVirtualDelegate = methodDispatchType == MethodDispatchType.Call;
    }

    /// <summary>Target a method on the given type with the given dispatch type and argument types.</summary>
    /// <param name="declaringType">The declaring type.</param>
    /// <param name="methodDispatchType">The dispatch type.</param>
    /// <param name="argumentTypes">The argument types.</param>
    public HarmonyDelegate(Type declaringType, MethodDispatchType methodDispatchType, params Type[] argumentTypes)
        : base(declaringType, MethodType.Normal, argumentTypes)
    {
        this.info.nonVirtualDelegate = methodDispatchType == MethodDispatchType.Call;
    }

    /// <summary>Target a method on the given type with dispatch type, argument types and modifiers.</summary>
    /// <param name="declaringType">The declaring type.</param>
    /// <param name="methodDispatchType">The dispatch type.</param>
    /// <param name="argumentTypes">The argument types.</param>
    /// <param name="argumentVariations">The argument modifiers.</param>
    public HarmonyDelegate(Type declaringType, MethodDispatchType methodDispatchType, Type[] argumentTypes, ArgumentType[] argumentVariations)
        : base(declaringType, MethodType.Normal, argumentTypes, argumentVariations)
    {
        this.info.nonVirtualDelegate = methodDispatchType == MethodDispatchType.Call;
    }

    /// <summary>Target a named method with the given dispatch type.</summary>
    /// <param name="declaringType">The declaring type.</param>
    /// <param name="methodName">The method name.</param>
    /// <param name="methodDispatchType">The dispatch type.</param>
    public HarmonyDelegate(Type declaringType, string methodName, MethodDispatchType methodDispatchType)
        : base(declaringType, methodName, MethodType.Normal)
    {
        this.info.nonVirtualDelegate = methodDispatchType == MethodDispatchType.Call;
    }

    /// <summary>Target a method by name.</summary>
    /// <param name="methodName">The method name.</param>
    public HarmonyDelegate(string methodName)
        : base(methodName)
    {
    }

    /// <summary>Target an overload by name and argument types.</summary>
    /// <param name="methodName">The method name.</param>
    /// <param name="argumentTypes">The argument types.</param>
    public HarmonyDelegate(string methodName, params Type[] argumentTypes)
        : base(methodName, argumentTypes)
    {
    }

    /// <summary>Target an overload by name, argument types and modifiers.</summary>
    /// <param name="methodName">The method name.</param>
    /// <param name="argumentTypes">The argument types.</param>
    /// <param name="argumentVariations">The argument modifiers.</param>
    public HarmonyDelegate(string methodName, Type[] argumentTypes, ArgumentType[] argumentVariations)
        : base(methodName, argumentTypes, argumentVariations)
    {
    }

    /// <summary>Target a named method with the given dispatch type.</summary>
    /// <param name="methodName">The method name.</param>
    /// <param name="methodDispatchType">The dispatch type.</param>
    public HarmonyDelegate(string methodName, MethodDispatchType methodDispatchType)
        : base(methodName, MethodType.Normal)
    {
        this.info.nonVirtualDelegate = methodDispatchType == MethodDispatchType.Call;
    }

    /// <summary>Set the dispatch type only.</summary>
    /// <param name="methodDispatchType">The dispatch type.</param>
    public HarmonyDelegate(MethodDispatchType methodDispatchType)
    {
        this.info.nonVirtualDelegate = methodDispatchType == MethodDispatchType.Call;
    }

    /// <summary>Set the dispatch type and target argument types.</summary>
    /// <param name="methodDispatchType">The dispatch type.</param>
    /// <param name="argumentTypes">The argument types.</param>
    public HarmonyDelegate(MethodDispatchType methodDispatchType, params Type[] argumentTypes)
        : base(MethodType.Normal, argumentTypes)
    {
        this.info.nonVirtualDelegate = methodDispatchType == MethodDispatchType.Call;
    }

    /// <summary>Set the dispatch type, target argument types and modifiers.</summary>
    /// <param name="methodDispatchType">The dispatch type.</param>
    /// <param name="argumentTypes">The argument types.</param>
    /// <param name="argumentVariations">The argument modifiers.</param>
    public HarmonyDelegate(MethodDispatchType methodDispatchType, Type[] argumentTypes, ArgumentType[] argumentVariations)
        : base(MethodType.Normal, argumentTypes, argumentVariations)
    {
        this.info.nonVirtualDelegate = methodDispatchType == MethodDispatchType.Call;
    }

    /// <summary>Target a method by argument types.</summary>
    /// <param name="argumentTypes">The argument types.</param>
    public HarmonyDelegate(Type[] argumentTypes)
        : base(argumentTypes)
    {
    }

    /// <summary>Target a method by argument types and modifiers.</summary>
    /// <param name="argumentTypes">The argument types.</param>
    /// <param name="argumentVariations">The argument modifiers.</param>
    public HarmonyDelegate(Type[] argumentTypes, ArgumentType[] argumentVariations)
        : base(argumentTypes, argumentVariations)
    {
    }
}

/// <summary>Declares a reverse patch stand-in. Not supported by the no-JIT facade.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
public class HarmonyReversePatch : HarmonyAttribute
{
    /// <summary>Set the reverse patch type.</summary>
    /// <param name="type">The reverse patch type.</param>
    public HarmonyReversePatch(HarmonyReversePatchType type = HarmonyReversePatchType.Original)
    {
        this.info.reversePatchType = type;
    }
}

/// <summary>Marks a patch class whose methods all patch the target declared on the class.</summary>
[AttributeUsage(AttributeTargets.Class)]
public class HarmonyPatchAll : HarmonyAttribute
{
}

/// <summary>Declares an injected argument by original name or index.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method | AttributeTargets.Parameter, AllowMultiple = true)]
public class HarmonyArgument : Attribute
{
    /// <summary>The name of the original argument.</summary>
    public string? OriginalName { get; private set; }

    /// <summary>The zero-based index of the original argument, or -1 when selected by name.</summary>
    public int Index { get; private set; }

    /// <summary>The new name of the argument.</summary>
    public string? NewName { get; private set; }

    /// <summary>Declare an argument by original name.</summary>
    /// <param name="originalName">The original argument name.</param>
    public HarmonyArgument(string originalName)
        : this(originalName, null)
    {
    }

    /// <summary>Declare an argument by index.</summary>
    /// <param name="index">The zero-based argument index.</param>
    public HarmonyArgument(int index)
        : this(index, null)
    {
    }

    /// <summary>Declare an argument by original name and rename it.</summary>
    /// <param name="originalName">The original argument name.</param>
    /// <param name="newName">The new argument name.</param>
    public HarmonyArgument(string originalName, string? newName)
    {
        this.OriginalName = originalName;
        this.Index = -1;
        this.NewName = newName;
    }

    /// <summary>Declare an argument by index and rename it.</summary>
    /// <param name="index">The zero-based argument index.</param>
    /// <param name="name">The new argument name.</param>
    public HarmonyArgument(int index, string? name)
    {
        this.OriginalName = null;
        this.Index = index;
        this.NewName = name;
    }
}
