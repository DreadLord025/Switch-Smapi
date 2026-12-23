using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace HarmonyLib;

/// <summary>Reflection helpers commonly used by Harmony mods to locate members at runtime.</summary>
/// <remarks>
/// All lookups are pure reflection and work under Mono AOT when metadata is preserved. Unlike real Harmony, this
/// facade never calls <c>Type.MakeGenericMethod</c>, <c>Delegate.CreateDelegate</c> or any code-generation API:
/// passing a non-empty <c>generics</c> array to the method lookup helpers throws <see cref="NotSupportedException"/>.
/// </remarks>
public static partial class AccessTools
{
    /// <summary>Binding flags matching every instance/static public/non-public field, property and method.</summary>
    public static readonly BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.GetField | BindingFlags.SetField | BindingFlags.GetProperty | BindingFlags.SetProperty;

    /// <summary>Like <see cref="all"/> but only for members declared directly on a type.</summary>
    public static readonly BindingFlags allDeclared = all | BindingFlags.DeclaredOnly;

    /// <summary>Whether the current runtime is Mono.</summary>
    public static bool IsMonoRuntime { get; } = Type.GetType("Mono.Runtime") is not null;

    /// <summary>Whether the current runtime reports itself as .NET Framework.</summary>
    public static bool IsNetFrameworkRuntime { get; } = RuntimeInformation.FrameworkDescription.StartsWith(".NET Framework", StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether the current runtime reports itself as .NET (Core) or .NET 5+.</summary>
    public static bool IsNetCoreRuntime { get; } = RuntimeInformation.FrameworkDescription.StartsWith(".NET ", StringComparison.OrdinalIgnoreCase) || RuntimeInformation.FrameworkDescription.StartsWith(".NET Core", StringComparison.OrdinalIgnoreCase);

    /// <summary>Get all loaded assemblies except Visual Studio internal assemblies.</summary>
    /// <returns>The loaded assemblies.</returns>
    public static IEnumerable<Assembly> AllAssemblies()
    {
        foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            string? fullName = assembly.FullName;
            if (fullName is null || !fullName.StartsWith("Microsoft.VisualStudio", StringComparison.Ordinal))
                yield return assembly;
        }
    }

    /// <summary>Get a type by full name, falling back to a simple-name match among all loaded types.</summary>
    /// <param name="name">The type name (optionally assembly-qualified).</param>
    /// <returns>The type, or <c>null</c> when it cannot be found.</returns>
    /// <exception cref="ArgumentNullException">The <paramref name="name"/> is <c>null</c>.</exception>
    public static Type? TypeByName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        Type? type = Type.GetType(name, throwOnError: false);
        if (type is not null)
            return type;

        foreach (Type candidate in AllTypes())
        {
            if (candidate.FullName == name)
                return candidate;
        }

        foreach (Type candidate in AllTypes())
        {
            if (candidate.Name == name)
                return candidate;
        }

        return null;
    }

    /// <summary>Get all loadable types from an assembly, tolerating partially loadable assemblies.</summary>
    /// <param name="assembly">The assembly.</param>
    /// <returns>The loadable types.</returns>
    /// <exception cref="ArgumentNullException">The <paramref name="assembly"/> is <c>null</c>.</exception>
    public static Type[] GetTypesFromAssembly(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);

        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            List<Type> types = new();
            foreach (Type? type in ex.Types)
            {
                if (type is not null)
                    types.Add(type);
            }
            return types.ToArray();
        }
        catch (NotSupportedException)
        {
            return Array.Empty<Type>();
        }
    }

    /// <summary>Enumerate all loadable types in all loaded assemblies.</summary>
    /// <returns>The types.</returns>
    public static IEnumerable<Type> AllTypes()
    {
        foreach (Assembly assembly in AllAssemblies())
        {
            foreach (Type type in GetTypesFromAssembly(assembly))
                yield return type;
        }
    }

    /// <summary>Apply a function while walking up the base-type hierarchy, stopping at the first non-null result.</summary>
    /// <typeparam name="T">The result type.</typeparam>
    /// <param name="type">The type to start at.</param>
    /// <param name="func">The evaluation function.</param>
    /// <returns>The first non-null result, or <c>null</c>.</returns>
    public static T? FindIncludingBaseTypes<T>(Type? type, Func<Type, T?> func) where T : class
    {
        while (type is not null)
        {
            T? value = func(type);
            if (value is not null)
                return value;
            type = type.BaseType;
        }
        return null;
    }

    /// <summary>Apply a function recursively over a type and its nested types, stopping at the first non-null result.</summary>
    /// <typeparam name="T">The result type.</typeparam>
    /// <param name="type">The type to start at.</param>
    /// <param name="func">The evaluation function.</param>
    /// <returns>The first non-null result, or <c>null</c>.</returns>
    public static T? FindIncludingInnerTypes<T>(Type? type, Func<Type, T?> func) where T : class
    {
        if (type is null)
            return null;

        T? value = func(type);
        if (value is not null)
            return value;

        foreach (Type nested in type.GetNestedTypes(all))
        {
            value = FindIncludingInnerTypes(nested, func);
            if (value is not null)
                return value;
        }

        return null;
    }

    /// <summary>Get a field declared directly on the given type.</summary>
    /// <param name="type">The declaring type.</param>
    /// <param name="name">The field name.</param>
    /// <returns>The field, or <c>null</c> when not found.</returns>
    public static FieldInfo? DeclaredField(Type? type, string? name)
    {
        if (type is null || name is null)
            return null;
        return type.GetField(name, allDeclared);
    }

    /// <summary>Get a field declared directly on the type named as <c>TypeFullName:FieldName</c>.</summary>
    /// <param name="typeColonName">The member in the form <c>TypeFullName:FieldName</c>.</param>
    /// <returns>The field, or <c>null</c> when not found.</returns>
    public static FieldInfo? DeclaredField(string typeColonName)
    {
        (Type? type, string name) = ParseTypeColonName(typeColonName);
        return DeclaredField(type, name);
    }

    /// <summary>Get a field declared directly on the given type by index.</summary>
    /// <param name="type">The declaring type.</param>
    /// <param name="idx">The zero-based index into the declared fields.</param>
    /// <returns>The field, or <c>null</c> when the index is out of range.</returns>
    public static FieldInfo? DeclaredField(Type? type, int idx)
    {
        if (type is null)
            return null;
        List<FieldInfo> fields = GetDeclaredFields(type);
        return idx >= 0 && idx < fields.Count ? fields[idx] : null;
    }

    /// <summary>Get a field by searching the type and all its base types.</summary>
    /// <param name="type">The type to start searching at.</param>
    /// <param name="name">The field name.</param>
    /// <returns>The field, or <c>null</c> when not found.</returns>
    public static FieldInfo? Field(Type? type, string? name)
    {
        if (type is null || name is null)
            return null;
        return FindIncludingBaseTypes(type, t => t.GetField(name, all));
    }

    /// <summary>Get a field by searching the type named as <c>TypeFullName:FieldName</c> and its base types.</summary>
    /// <param name="typeColonName">The member in the form <c>TypeFullName:FieldName</c>.</param>
    /// <returns>The field, or <c>null</c> when not found.</returns>
    public static FieldInfo? Field(string typeColonName)
    {
        (Type? type, string name) = ParseTypeColonName(typeColonName);
        return Field(type, name);
    }

    /// <summary>Get a property declared directly on the given type.</summary>
    /// <param name="type">The declaring type.</param>
    /// <param name="name">The property name.</param>
    /// <returns>The property, or <c>null</c> when not found.</returns>
    public static PropertyInfo? DeclaredProperty(Type? type, string? name)
    {
        if (type is null || name is null)
            return null;
        return type.GetProperty(name, allDeclared);
    }

    /// <summary>Get a property declared directly on the type named as <c>TypeFullName:PropertyName</c>.</summary>
    /// <param name="typeColonName">The member in the form <c>TypeFullName:PropertyName</c>.</param>
    /// <returns>The property, or <c>null</c> when not found.</returns>
    public static PropertyInfo? DeclaredProperty(string typeColonName)
    {
        (Type? type, string name) = ParseTypeColonName(typeColonName);
        return DeclaredProperty(type, name);
    }

    /// <summary>Get the getter of a property declared directly on the given type.</summary>
    /// <param name="type">The declaring type.</param>
    /// <param name="name">The property name.</param>
    /// <returns>The getter method, or <c>null</c> when not found.</returns>
    public static MethodInfo? DeclaredPropertyGetter(Type? type, string? name)
    {
        return DeclaredProperty(type, name)?.GetGetMethod(nonPublic: true);
    }

    /// <summary>Get the getter of a property declared directly on the type named as <c>TypeFullName:PropertyName</c>.</summary>
    /// <param name="typeColonName">The member in the form <c>TypeFullName:PropertyName</c>.</param>
    /// <returns>The getter method, or <c>null</c> when not found.</returns>
    public static MethodInfo? DeclaredPropertyGetter(string typeColonName)
    {
        return DeclaredProperty(typeColonName)?.GetGetMethod(nonPublic: true);
    }

    /// <summary>Get the setter of a property declared directly on the given type.</summary>
    /// <param name="type">The declaring type.</param>
    /// <param name="name">The property name.</param>
    /// <returns>The setter method, or <c>null</c> when not found.</returns>
    public static MethodInfo? DeclaredPropertySetter(Type? type, string? name)
    {
        return DeclaredProperty(type, name)?.GetSetMethod(nonPublic: true);
    }

    /// <summary>Get the setter of a property declared directly on the type named as <c>TypeFullName:PropertyName</c>.</summary>
    /// <param name="typeColonName">The member in the form <c>TypeFullName:PropertyName</c>.</param>
    /// <returns>The setter method, or <c>null</c> when not found.</returns>
    public static MethodInfo? DeclaredPropertySetter(string typeColonName)
    {
        return DeclaredProperty(typeColonName)?.GetSetMethod(nonPublic: true);
    }

    /// <summary>Get a property by searching the type and all its base types.</summary>
    /// <param name="type">The type to start searching at.</param>
    /// <param name="name">The property name.</param>
    /// <returns>The property, or <c>null</c> when not found.</returns>
    public static PropertyInfo? Property(Type? type, string? name)
    {
        if (type is null || name is null)
            return null;
        return FindIncludingBaseTypes(type, t => t.GetProperty(name, all));
    }

    /// <summary>Get a property by searching the type named as <c>TypeFullName:PropertyName</c> and its base types.</summary>
    /// <param name="typeColonName">The member in the form <c>TypeFullName:PropertyName</c>.</param>
    /// <returns>The property, or <c>null</c> when not found.</returns>
    public static PropertyInfo? Property(string typeColonName)
    {
        (Type? type, string name) = ParseTypeColonName(typeColonName);
        return Property(type, name);
    }

    /// <summary>Get the getter of a property by searching the type and all its base types.</summary>
    /// <param name="type">The type to start searching at.</param>
    /// <param name="name">The property name.</param>
    /// <returns>The getter method, or <c>null</c> when not found.</returns>
    public static MethodInfo? PropertyGetter(Type? type, string? name)
    {
        return Property(type, name)?.GetGetMethod(nonPublic: true);
    }

    /// <summary>Get the getter of a property by searching the type named as <c>TypeFullName:PropertyName</c> and its base types.</summary>
    /// <param name="typeColonName">The member in the form <c>TypeFullName:PropertyName</c>.</param>
    /// <returns>The getter method, or <c>null</c> when not found.</returns>
    public static MethodInfo? PropertyGetter(string typeColonName)
    {
        return Property(typeColonName)?.GetGetMethod(nonPublic: true);
    }

    /// <summary>Get the setter of a property by searching the type and all its base types.</summary>
    /// <param name="type">The type to start searching at.</param>
    /// <param name="name">The property name.</param>
    /// <returns>The setter method, or <c>null</c> when not found.</returns>
    public static MethodInfo? PropertySetter(Type? type, string? name)
    {
        return Property(type, name)?.GetSetMethod(nonPublic: true);
    }

    /// <summary>Get the setter of a property by searching the type named as <c>TypeFullName:PropertyName</c> and its base types.</summary>
    /// <param name="typeColonName">The member in the form <c>TypeFullName:PropertyName</c>.</param>
    /// <returns>The setter method, or <c>null</c> when not found.</returns>
    public static MethodInfo? PropertySetter(string typeColonName)
    {
        return Property(typeColonName)?.GetSetMethod(nonPublic: true);
    }

    /// <summary>Get a method declared directly on the given type.</summary>
    /// <param name="type">The declaring type.</param>
    /// <param name="name">The method name.</param>
    /// <param name="parameters">Optional parameter types to select an overload.</param>
    /// <param name="generics">Optional generic method type arguments. Non-empty values are not supported in the no-JIT facade.</param>
    /// <returns>The method, or <c>null</c> when not found.</returns>
    /// <exception cref="NotSupportedException"><paramref name="generics"/> is non-empty.</exception>
    public static MethodInfo? DeclaredMethod(Type? type, string? name, Type[]? parameters = null, Type[]? generics = null)
    {
        if (type is null || name is null)
            return null;

        MethodInfo? method = parameters is not null
            ? type.GetMethod(name, allDeclared, binder: null, types: parameters, modifiers: null)
            : type.GetMethod(name, allDeclared);
        if (method is null)
            return null;

        if (generics is { Length: > 0 })
            throw new NotSupportedException("AccessTools.DeclaredMethod: generic method construction is not supported in the no-JIT Harmony facade.");

        return method;
    }

    /// <summary>Get a method declared directly on the type named as <c>TypeFullName:MethodName</c>.</summary>
    /// <param name="typeColonName">The member in the form <c>TypeFullName:MethodName</c>.</param>
    /// <param name="parameters">Optional parameter types to select an overload.</param>
    /// <param name="generics">Optional generic method type arguments. Non-empty values are not supported in the no-JIT facade.</param>
    /// <returns>The method, or <c>null</c> when not found.</returns>
    public static MethodInfo? DeclaredMethod(string typeColonName, Type[]? parameters = null, Type[]? generics = null)
    {
        (Type? type, string name) = ParseTypeColonName(typeColonName);
        return DeclaredMethod(type, name, parameters, generics);
    }

    /// <summary>Get a method by searching the type and all its base types.</summary>
    /// <param name="type">The type to start searching at.</param>
    /// <param name="name">The method name.</param>
    /// <param name="parameters">Optional parameter types to select an overload.</param>
    /// <param name="generics">Optional generic method type arguments. Non-empty values are not supported in the no-JIT facade.</param>
    /// <returns>The method, or <c>null</c> when not found.</returns>
    /// <exception cref="AmbiguousMatchException">Several methods match and no parameter types were given.</exception>
    /// <exception cref="NotSupportedException"><paramref name="generics"/> is non-empty.</exception>
    public static MethodInfo? Method(Type? type, string? name, Type[]? parameters = null, Type[]? generics = null)
    {
        if (type is null || name is null)
            return null;

        MethodInfo? method;
        if (parameters is not null)
        {
            method = FindIncludingBaseTypes(type, t => t.GetMethod(name, all, binder: null, types: parameters, modifiers: null));
        }
        else
        {
            try
            {
                method = FindIncludingBaseTypes(type, t => t.GetMethod(name, all));
            }
            catch (AmbiguousMatchException)
            {
                // match Harmony: if the name is overloaded, retry with a parameterless signature
                method = FindIncludingBaseTypes(type, t => t.GetMethod(name, all, binder: null, types: Type.EmptyTypes, modifiers: null));
                if (method is null)
                    throw;
            }
        }

        if (method is null)
            return null;

        if (generics is { Length: > 0 })
            throw new NotSupportedException("AccessTools.Method: generic method construction is not supported in the no-JIT Harmony facade.");

        return method;
    }

    /// <summary>Get a method by searching the type named as <c>TypeFullName:MethodName</c> and its base types.</summary>
    /// <param name="typeColonName">The member in the form <c>TypeFullName:MethodName</c>.</param>
    /// <param name="parameters">Optional parameter types to select an overload.</param>
    /// <param name="generics">Optional generic method type arguments. Non-empty values are not supported in the no-JIT facade.</param>
    /// <returns>The method, or <c>null</c> when not found.</returns>
    public static MethodInfo? Method(string typeColonName, Type[]? parameters = null, Type[]? generics = null)
    {
        (Type? type, string name) = ParseTypeColonName(typeColonName);
        return Method(type, name, parameters, generics);
    }

    /// <summary>Get a method by name on a type.</summary>
    /// <param name="type">The type to search.</param>
    /// <param name="name">The method name.</param>
    /// <param name="parameters">Optional parameter types to select an overload.</param>
    /// <returns>The method, or <c>null</c> when not found.</returns>
    /// <remarks>This is a facade convenience alias for <see cref="Method(Type, string, Type[], Type[])"/>; the real Harmony 2.2.2/2.3.x API has no <c>MethodNamed</c> helper.</remarks>
    public static MethodInfo? MethodNamed(Type? type, string? name, Type[]? parameters = null)
    {
        return Method(type, name, parameters);
    }

    /// <summary>Get a method by name from a type named as <c>TypeFullName:MethodName</c>.</summary>
    /// <param name="typeColonName">The member in the form <c>TypeFullName:MethodName</c>.</param>
    /// <param name="parameters">Optional parameter types to select an overload.</param>
    /// <returns>The method, or <c>null</c> when not found.</returns>
    /// <remarks>This is a facade convenience alias for <see cref="Method(string, Type[], Type[])"/>; the real Harmony 2.2.2/2.3.x API has no <c>MethodNamed</c> helper.</remarks>
    public static MethodInfo? MethodNamed(string typeColonName, Type[]? parameters = null)
    {
        return Method(typeColonName, parameters);
    }

    /// <summary>Get the compiler-generated <c>MoveNext</c> method of an enumerator returned by a method, using a nested-type name heuristic.</summary>
    /// <param name="method">The enumerator-returning method.</param>
    /// <returns>The <c>MoveNext</c> method, or <c>null</c> when it cannot be resolved without reading IL.</returns>
    /// <remarks>The real Harmony implementation reads the method body IL; the no-JIT facade uses the compiler-generated nested type name (<c>&lt;MethodName&gt;d__*</c>) instead, which covers C# iterator methods.</remarks>
    public static MethodInfo? EnumeratorMoveNext(MethodBase? method)
    {
        if (method?.DeclaringType is null || string.IsNullOrEmpty(method.Name))
            return null;

        string prefix = "<" + method.Name + ">d__";
        foreach (Type nested in method.DeclaringType.GetNestedTypes(all))
        {
            if (nested.Name.StartsWith(prefix, StringComparison.Ordinal))
                return Method(nested, "MoveNext");
        }

        return null;
    }

    /// <summary>Get the names of all methods declared on a type.</summary>
    /// <param name="type">The declaring type.</param>
    /// <returns>The method names.</returns>
    public static List<string> GetMethodNames(Type? type)
    {
        List<string> names = new();
        if (type is null)
            return names;
        foreach (MethodInfo method in GetDeclaredMethods(type))
            names.Add(method.Name);
        return names;
    }

    /// <summary>Get the names of all methods declared on the type of an instance.</summary>
    /// <param name="instance">The instance.</param>
    /// <returns>The method names.</returns>
    public static List<string> GetMethodNames(object? instance)
    {
        return GetMethodNames(instance?.GetType());
    }

    /// <summary>Get the names of all fields declared on a type.</summary>
    /// <param name="type">The declaring type.</param>
    /// <returns>The field names.</returns>
    public static List<string> GetFieldNames(Type? type)
    {
        List<string> names = new();
        if (type is null)
            return names;
        foreach (FieldInfo field in GetDeclaredFields(type))
            names.Add(field.Name);
        return names;
    }

    /// <summary>Get the names of all fields declared on the type of an instance.</summary>
    /// <param name="instance">The instance.</param>
    /// <returns>The field names.</returns>
    public static List<string> GetFieldNames(object? instance)
    {
        return GetFieldNames(instance?.GetType());
    }

    /// <summary>Get the names of all properties declared on a type.</summary>
    /// <param name="type">The declaring type.</param>
    /// <returns>The property names.</returns>
    public static List<string> GetPropertyNames(Type? type)
    {
        List<string> names = new();
        if (type is null)
            return names;
        foreach (PropertyInfo property in GetDeclaredProperties(type))
            names.Add(property.Name);
        return names;
    }

    /// <summary>Get the names of all properties declared on the type of an instance.</summary>
    /// <param name="instance">The instance.</param>
    /// <returns>The property names.</returns>
    public static List<string> GetPropertyNames(object? instance)
    {
        return GetPropertyNames(instance?.GetType());
    }

    /// <summary>Get the value type of a field, property, event or method member.</summary>
    /// <param name="member">The member.</param>
    /// <returns>The member value type.</returns>
    /// <exception cref="ArgumentException">The member is not an event, field, method or property.</exception>
    public static Type GetUnderlyingType(this MemberInfo member)
    {
        return member.MemberType switch
        {
            MemberTypes.Event => ((EventInfo)member).EventHandlerType ?? typeof(void),
            MemberTypes.Field => ((FieldInfo)member).FieldType,
            MemberTypes.Method => ((MethodInfo)member).ReturnType,
            MemberTypes.Property => ((PropertyInfo)member).PropertyType,
            _ => throw new ArgumentException("Member must be of type EventInfo, FieldInfo, MethodInfo, or PropertyInfo", nameof(member))
        };
    }

    /// <summary>Test whether a member is declared directly on its reflected type.</summary>
    /// <typeparam name="T">The member type.</typeparam>
    /// <param name="member">The member.</param>
    /// <returns><c>true</c> if the member's declaring type equals its reflected type.</returns>
    public static bool IsDeclaredMember<T>(this T member) where T : MemberInfo
    {
        return member.DeclaringType == member.ReflectedType;
    }

    /// <summary>Get the member as declared on its declaring type.</summary>
    /// <typeparam name="T">The member type.</typeparam>
    /// <param name="member">The member.</param>
    /// <returns>The declared member, or the given member when it is already declared or has no declaring type.</returns>
    public static T GetDeclaredMember<T>(this T member) where T : MemberInfo
    {
        if (member.DeclaringType is null || member.IsDeclaredMember())
            return member;

        int metadataToken = member.MetadataToken;
        foreach (MemberInfo candidate in member.DeclaringType.GetMembers(all))
        {
            if (candidate.MetadataToken == metadataToken)
                return (T)candidate;
        }
        return member;
    }

    /// <summary>Get a constructor declared directly on the given type.</summary>
    /// <param name="type">The declaring type.</param>
    /// <param name="parameters">The parameter types, or <c>null</c> for a parameterless constructor.</param>
    /// <param name="searchForStatic">Whether to look for a static constructor.</param>
    /// <returns>The constructor, or <c>null</c> when not found.</returns>
    public static ConstructorInfo? DeclaredConstructor(Type? type, Type[]? parameters = null, bool searchForStatic = false)
    {
        if (type is null)
            return null;

        parameters ??= Type.EmptyTypes;
        BindingFlags flags = searchForStatic
            ? allDeclared & ~BindingFlags.Instance
            : allDeclared & ~BindingFlags.Static;
        return type.GetConstructor(flags, binder: null, types: parameters, modifiers: null);
    }

    /// <summary>Get a constructor by searching the type and all its base types.</summary>
    /// <param name="type">The type to start searching at.</param>
    /// <param name="parameters">The parameter types, or <c>null</c> for a parameterless constructor.</param>
    /// <param name="searchForStatic">Whether to look for a static constructor.</param>
    /// <returns>The constructor, or <c>null</c> when not found.</returns>
    public static ConstructorInfo? Constructor(Type? type, Type[]? parameters = null, bool searchForStatic = false)
    {
        if (type is null)
            return null;

        parameters ??= Type.EmptyTypes;
        BindingFlags flags = searchForStatic
            ? all & ~BindingFlags.Instance
            : all & ~BindingFlags.Static;
        return FindIncludingBaseTypes(type, t => t.GetConstructor(flags, binder: null, types: parameters, modifiers: null));
    }

    /// <summary>Get all constructors declared on the given type.</summary>
    /// <param name="type">The declaring type.</param>
    /// <param name="searchForStatic">Whether to include only static (<c>true</c>) or only instance (<c>false</c>) constructors; <c>null</c> includes both.</param>
    /// <returns>The constructors.</returns>
    public static List<ConstructorInfo> GetDeclaredConstructors(Type? type, bool? searchForStatic = null)
    {
        List<ConstructorInfo> result = new();
        if (type is null)
            return result;

        BindingFlags flags = allDeclared;
        if (searchForStatic.HasValue)
        {
            flags = searchForStatic.Value
                ? flags & ~BindingFlags.Instance
                : flags & ~BindingFlags.Static;
        }

        foreach (ConstructorInfo constructor in type.GetConstructors(flags))
        {
            if (constructor.DeclaringType == type)
                result.Add(constructor);
        }
        return result;
    }

    /// <summary>Get all methods declared directly on the given type.</summary>
    /// <param name="type">The declaring type.</param>
    /// <returns>The methods.</returns>
    public static List<MethodInfo> GetDeclaredMethods(Type? type)
    {
        if (type is null)
            return new List<MethodInfo>();
        return new List<MethodInfo>(type.GetMethods(allDeclared));
    }

    /// <summary>Get all properties declared directly on the given type.</summary>
    /// <param name="type">The declaring type.</param>
    /// <returns>The properties.</returns>
    public static List<PropertyInfo> GetDeclaredProperties(Type? type)
    {
        if (type is null)
            return new List<PropertyInfo>();
        return new List<PropertyInfo>(type.GetProperties(allDeclared));
    }

    /// <summary>Get all fields declared directly on the given type.</summary>
    /// <param name="type">The declaring type.</param>
    /// <returns>The fields.</returns>
    public static List<FieldInfo> GetDeclaredFields(Type? type)
    {
        if (type is null)
            return new List<FieldInfo>();
        return new List<FieldInfo>(type.GetFields(allDeclared));
    }

    /// <summary>Get the return type of a method, or the declaring type of a constructor.</summary>
    /// <param name="methodOrConstructor">The method or constructor.</param>
    /// <returns>The return type.</returns>
    /// <exception cref="ArgumentNullException">The <paramref name="methodOrConstructor"/> is <c>null</c>.</exception>
    public static Type GetReturnedType(MethodBase methodOrConstructor)
    {
        ArgumentNullException.ThrowIfNull(methodOrConstructor);
        return methodOrConstructor is MethodInfo method ? method.ReturnType : methodOrConstructor.DeclaringType ?? typeof(void);
    }

    /// <summary>Get a nested type by name, searching the type and its base types.</summary>
    /// <param name="type">The type to start searching at.</param>
    /// <param name="name">The nested type name.</param>
    /// <returns>The nested type, or <c>null</c> when not found.</returns>
    public static Type? Inner(Type? type, string? name)
    {
        if (type is null || name is null)
            return null;
        return FindIncludingBaseTypes(type, t => t.GetNestedType(name, all));
    }

    /// <summary>Get the first nested type declared on a type that matches a predicate.</summary>
    /// <param name="type">The declaring type.</param>
    /// <param name="predicate">The predicate.</param>
    /// <returns>The nested type, or <c>null</c> when not found.</returns>
    public static Type? FirstInner(Type? type, Func<Type, bool>? predicate)
    {
        if (type is null || predicate is null)
            return null;
        foreach (Type nested in type.GetNestedTypes(all))
        {
            if (predicate(nested))
                return nested;
        }
        return null;
    }

    /// <summary>Get the first method declared on a type that matches a predicate.</summary>
    /// <param name="type">The declaring type.</param>
    /// <param name="predicate">The predicate.</param>
    /// <returns>The method, or <c>null</c> when not found.</returns>
    public static MethodInfo? FirstMethod(Type? type, Func<MethodInfo, bool>? predicate)
    {
        if (type is null || predicate is null)
            return null;
        foreach (MethodInfo method in type.GetMethods(allDeclared))
        {
            if (predicate(method))
                return method;
        }
        return null;
    }

    /// <summary>Get the first constructor declared on a type that matches a predicate.</summary>
    /// <param name="type">The declaring type.</param>
    /// <param name="predicate">The predicate.</param>
    /// <returns>The constructor, or <c>null</c> when not found.</returns>
    public static ConstructorInfo? FirstConstructor(Type? type, Func<ConstructorInfo, bool>? predicate)
    {
        if (type is null || predicate is null)
            return null;
        foreach (ConstructorInfo constructor in type.GetConstructors(allDeclared))
        {
            if (predicate(constructor))
                return constructor;
        }
        return null;
    }

    /// <summary>Get the first property declared on a type that matches a predicate.</summary>
    /// <param name="type">The declaring type.</param>
    /// <param name="predicate">The predicate.</param>
    /// <returns>The property, or <c>null</c> when not found.</returns>
    public static PropertyInfo? FirstProperty(Type? type, Func<PropertyInfo, bool>? predicate)
    {
        if (type is null || predicate is null)
            return null;
        foreach (PropertyInfo property in type.GetProperties(allDeclared))
        {
            if (predicate(property))
                return property;
        }
        return null;
    }

    /// <summary>Get the runtime type of each object in an array, using <see cref="object"/> for null entries.</summary>
    /// <param name="parameters">The objects.</param>
    /// <returns>The types (empty when <paramref name="parameters"/> is <c>null</c>).</returns>
    public static Type[] GetTypes(object?[]? parameters)
    {
        if (parameters is null)
            return Array.Empty<Type>();

        Type[] types = new Type[parameters.Length];
        for (int i = 0; i < parameters.Length; i++)
            types[i] = parameters[i]?.GetType() ?? typeof(object);
        return types;
    }

    /// <summary>Build an argument array matching the method signature from a set of candidate inputs.</summary>
    /// <param name="method">The method or constructor.</param>
    /// <param name="inputs">The candidate inputs in any order.</param>
    /// <returns>The arguments matching each parameter, using default values for missing inputs.</returns>
    public static object?[] ActualParameters(MethodBase method, object?[]? inputs)
    {
        ArgumentNullException.ThrowIfNull(method);

        List<Type?> inputTypes = new();
        if (inputs is not null)
        {
            foreach (object? input in inputs)
                inputTypes.Add(input?.GetType());
        }

        ParameterInfo[] parameters = method.GetParameters();
        object?[] result = new object?[parameters.Length];
        for (int i = 0; i < parameters.Length; i++)
        {
            Type parameterType = parameters[i].ParameterType;
            int match = -1;
            for (int j = 0; j < inputTypes.Count; j++)
            {
                Type? inputType = inputTypes[j];
                if (inputType is not null && parameterType.IsAssignableFrom(inputType))
                {
                    match = j;
                    break;
                }
            }
            result[i] = match >= 0 ? inputs![match] : GetDefaultValue(parameterType);
        }
        return result;
    }

    /// <summary>Throw a <see cref="MissingMemberException"/> listing the available field and property names.</summary>
    /// <param name="type">The type inspected.</param>
    /// <param name="names">The missing member names.</param>
    /// <exception cref="MissingMemberException">Always thrown.</exception>
    public static void ThrowMissingMemberException(Type? type, params string[] names)
    {
        string fields = string.Join(",", GetFieldNames(type));
        string properties = string.Join(",", GetPropertyNames(type));
        throw new MissingMemberException(string.Join(",", names ?? Array.Empty<string>()) + "; available fields: " + fields + "; available properties: " + properties);
    }

    /// <summary>Get the default value for a type.</summary>
    /// <param name="type">The type.</param>
    /// <returns>The default value (<c>null</c> for reference types and <see cref="void"/>).</returns>
    public static object? GetDefaultValue(Type? type)
    {
        if (type is null || type == typeof(void))
            return null;
        return type.IsValueType ? Activator.CreateInstance(type) : null;
    }

    /// <summary>Create an instance of a type using its parameterless constructor (public or non-public).</summary>
    /// <param name="type">The type to instantiate.</param>
    /// <returns>The new instance.</returns>
    /// <exception cref="ArgumentNullException">The <paramref name="type"/> is <c>null</c>.</exception>
    /// <exception cref="MissingMethodException">The type has no parameterless constructor.</exception>
    /// <remarks>Unlike real Harmony, the facade doesn't create uninitialized objects (that API is not AOT-safe).</remarks>
    public static object CreateInstance(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);

        ConstructorInfo? constructor = type.GetConstructor(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, binder: null, CallingConventions.Any, Type.EmptyTypes, modifiers: null);
        if (constructor is not null)
            return constructor.Invoke(null);

        if (type.IsValueType)
            return Activator.CreateInstance(type)!;

        throw new MissingMethodException($"No parameterless constructor found for {type.FullName}; uninitialized object creation is not supported in the no-JIT Harmony facade.");
    }

    /// <summary>Create an instance of a type using its parameterless constructor (public or non-public).</summary>
    /// <typeparam name="T">The type to instantiate.</typeparam>
    /// <returns>The new instance.</returns>
    public static T CreateInstance<T>()
    {
        return (T)CreateInstance(typeof(T));
    }

    /// <summary>Test whether a type is a non-primitive, non-enum value type other than <see cref="void"/>.</summary>
    /// <param name="type">The type.</param>
    /// <returns><c>true</c> for structs.</returns>
    public static bool IsStruct(Type? type)
    {
        return type is not null && type.IsValueType && !IsValue(type) && !IsVoid(type);
    }

    /// <summary>Test whether a type is a reference type.</summary>
    /// <param name="type">The type.</param>
    /// <returns><c>true</c> for classes, interfaces, arrays and delegates.</returns>
    public static bool IsClass(Type? type)
    {
        return type is not null && !type.IsValueType;
    }

    /// <summary>Test whether a type is primitive or an enum.</summary>
    /// <param name="type">The type.</param>
    /// <returns><c>true</c> for primitive types and enums.</returns>
    public static bool IsValue(Type? type)
    {
        if (type is null)
            return false;
        return type.IsPrimitive || type.IsEnum;
    }

    /// <summary>Test whether a type is an integer type.</summary>
    /// <param name="type">The type.</param>
    /// <returns><c>true</c> for integer types.</returns>
    public static bool IsInteger(Type? type)
    {
        if (type is null)
            return false;
        switch (Type.GetTypeCode(type))
        {
            case TypeCode.SByte:
            case TypeCode.Byte:
            case TypeCode.Int16:
            case TypeCode.UInt16:
            case TypeCode.Int32:
            case TypeCode.UInt32:
            case TypeCode.Int64:
            case TypeCode.UInt64:
                return true;
            default:
                return false;
        }
    }

    /// <summary>Test whether a type is a floating point type.</summary>
    /// <param name="type">The type.</param>
    /// <returns><c>true</c> for <see cref="float"/>, <see cref="double"/> and <see cref="decimal"/>.</returns>
    public static bool IsFloatingPoint(Type? type)
    {
        if (type is null)
            return false;
        switch (Type.GetTypeCode(type))
        {
            case TypeCode.Single:
            case TypeCode.Double:
            case TypeCode.Decimal:
                return true;
            default:
                return false;
        }
    }

    /// <summary>Test whether a type is numeric.</summary>
    /// <param name="type">The type.</param>
    /// <returns><c>true</c> for integer and floating point types.</returns>
    public static bool IsNumber(Type? type)
    {
        return IsInteger(type) || IsFloatingPoint(type);
    }

    /// <summary>Test whether a type is <see cref="void"/>.</summary>
    /// <param name="type">The type.</param>
    /// <returns><c>true</c> for <see cref="void"/>.</returns>
    public static bool IsVoid(Type? type)
    {
        return type == typeof(void);
    }

    /// <summary>Test whether a generic type argument is a <see cref="Nullable{T}"/>.</summary>
    /// <typeparam name="T">The static type of the instance.</typeparam>
    /// <param name="instance">The instance (unused).</param>
    /// <returns><c>true</c> if <typeparamref name="T"/> is a nullable value type.</returns>
    public static bool IsOfNullableType<T>(T instance)
    {
        _ = instance;
        return Nullable.GetUnderlyingType(typeof(T)) is not null;
    }

    /// <summary>Test whether a member is static.</summary>
    /// <param name="member">The member.</param>
    /// <returns><c>true</c> if the member is static.</returns>
    /// <exception cref="ArgumentNullException">The <paramref name="member"/> is <c>null</c>.</exception>
    public static bool IsStatic(MemberInfo member)
    {
        ArgumentNullException.ThrowIfNull(member);
        return member.MemberType switch
        {
            MemberTypes.Constructor or MemberTypes.Method => ((MethodBase)member).IsStatic,
            MemberTypes.Event => IsStatic((EventInfo)member),
            MemberTypes.Field => ((FieldInfo)member).IsStatic,
            MemberTypes.Property => IsStatic((PropertyInfo)member),
            MemberTypes.TypeInfo or MemberTypes.NestedType => IsStatic((Type)member),
            _ => false
        };
    }

    /// <summary>Test whether a type is static (abstract and sealed).</summary>
    /// <param name="type">The type.</param>
    /// <returns><c>true</c> for static classes.</returns>
    public static bool IsStatic(Type? type)
    {
        return type is not null && type.IsAbstract && type.IsSealed;
    }

    /// <summary>Test whether a property is static.</summary>
    /// <param name="propertyInfo">The property.</param>
    /// <returns><c>true</c> if the getter or setter is static.</returns>
    public static bool IsStatic(PropertyInfo? propertyInfo)
    {
        if (propertyInfo is null)
            return false;
        if (propertyInfo.GetGetMethod(nonPublic: true) is { IsStatic: true })
            return true;
        return propertyInfo.GetSetMethod(nonPublic: true) is { IsStatic: true };
    }

    /// <summary>Test whether an event is static.</summary>
    /// <param name="eventInfo">The event.</param>
    /// <returns><c>true</c> if the add or remove accessor is static.</returns>
    public static bool IsStatic(EventInfo? eventInfo)
    {
        if (eventInfo is null)
            return false;
        if (eventInfo.GetAddMethod(nonPublic: true) is { IsStatic: true })
            return true;
        return eventInfo.GetRemoveMethod(nonPublic: true) is { IsStatic: true };
    }

    /// <summary>Compute a combined hash code for a sequence of objects.</summary>
    /// <param name="objects">The objects.</param>
    /// <returns>The combined hash code.</returns>
    public static int CombinedHashCode(IEnumerable<object> objects)
    {
        unchecked
        {
            int hash = 17;
            if (objects is not null)
            {
                foreach (object obj in objects)
                    hash = hash * 31 + (obj?.GetHashCode() ?? 0);
            }
            return hash;
        }
    }

    /// <summary>Rethrow an exception while preserving its stack trace where possible.</summary>
    /// <param name="exception">The exception to rethrow.</param>
    public static void RethrowException(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(exception).Throw();
    }

    /// <summary>Parse a <c>TypeFullName:MemberName</c> string into a resolved type and member name.</summary>
    /// <param name="typeColonName">The member string.</param>
    /// <returns>The resolved type (possibly <c>null</c>) and member name.</returns>
    /// <exception cref="ArgumentNullException">The <paramref name="typeColonName"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">The string isn't in the form <c>TypeFullName:MemberName</c>.</exception>
    private static (Type? Type, string Name) ParseTypeColonName(string typeColonName)
    {
        ArgumentNullException.ThrowIfNull(typeColonName);

        string[] parts = typeColonName.Split(':');
        if (parts.Length != 2)
            throw new ArgumentException("must be specified as 'Namespace.Type1.Type2:MemberName'", nameof(typeColonName));

        return (TypeByName(parts[0]), parts[1]);
    }
}
