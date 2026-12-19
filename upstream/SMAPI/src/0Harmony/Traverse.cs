using System;
using System.Collections.Generic;
using System.Reflection;

namespace HarmonyLib;

/// <summary>A reflection helper to read and write private members.</summary>
/// <typeparam name="T">The result type returned by <see cref="Value"/>.</typeparam>
public class Traverse<T>
{
    /// <summary>The wrapped traverse instance.</summary>
    private readonly Traverse traverse;

    /// <summary>Create a typed traverse from an existing instance.</summary>
    /// <param name="traverse">The existing traverse instance.</param>
    /// <exception cref="ArgumentNullException">The <paramref name="traverse"/> is <c>null</c>.</exception>
    public Traverse(Traverse traverse)
    {
        ArgumentNullException.ThrowIfNull(traverse);
        this.traverse = traverse;
    }

    /// <summary>Get or set the current value.</summary>
    public T Value
    {
        get => this.traverse.GetValue<T>();
        set => this.traverse.SetValue(value);
    }
}

/// <summary>A reflection helper to read, write and invoke private members without generating code.</summary>
/// <remarks>
/// This is a pure-reflection implementation of the commonly used Harmony <c>Traverse</c> API. Missing members
/// resolve to an empty traverse (whose <see cref="GetValue()"/> returns <c>null</c>) like in real Harmony.
/// </remarks>
public class Traverse
{
    /// <summary>The target instance (or <c>null</c> for type/static traversal).</summary>
    private readonly object? root;

    /// <summary>The current type (the target type, or the value type of the selected member).</summary>
    private readonly Type? type;

    /// <summary>The selected field or property.</summary>
    private readonly MemberInfo? info;

    /// <summary>The selected method.</summary>
    private readonly MethodInfo? method;

    /// <summary>The property index or method arguments.</summary>
    private readonly object?[]? parameters;

    /// <summary>Create an empty traverse.</summary>
    private Traverse()
    {
    }

    /// <summary>Create a traverse over all instances of a type.</summary>
    /// <param name="type">The type to traverse.</param>
    public Traverse(Type type)
        : this(null, type, null, null, null)
    {
    }

    /// <summary>Create a traverse over an object instance (or a <see cref="Type"/> for static access).</summary>
    /// <param name="root">The instance, or a <see cref="Type"/>.</param>
    public Traverse(object? root)
    {
        if (root is Type rootType)
        {
            this.type = rootType;
        }
        else if (root is not null)
        {
            this.root = root;
            this.type = root.GetType();
        }
    }

    /// <summary>Create a traverse node for a selected member.</summary>
    /// <param name="root">The target instance.</param>
    /// <param name="type">The member value type.</param>
    /// <param name="info">The selected field or property.</param>
    /// <param name="method">The selected method.</param>
    /// <param name="parameters">The property index or method arguments.</param>
    private Traverse(object? root, Type? type, MemberInfo? info, MethodInfo? method, object?[]? parameters)
    {
        this.root = root;
        this.type = type;
        this.info = info;
        this.method = method;
        this.parameters = parameters;
    }

    /// <summary>Create a traverse over all instances of a type.</summary>
    /// <param name="type">The type to traverse.</param>
    /// <returns>The traverse.</returns>
    public static Traverse Create(Type type)
    {
        return new Traverse(type);
    }

    /// <summary>Create a traverse over all instances of a type.</summary>
    /// <typeparam name="T">The type to traverse.</typeparam>
    /// <returns>The traverse.</returns>
    public static Traverse Create<T>()
    {
        return new Traverse(typeof(T));
    }

    /// <summary>Create a traverse over an object instance.</summary>
    /// <param name="root">The instance.</param>
    /// <returns>The traverse.</returns>
    public static Traverse Create(object root)
    {
        return new Traverse(root);
    }

    /// <summary>Create a traverse over the type with the given name.</summary>
    /// <param name="name">The type name.</param>
    /// <returns>The traverse, or an empty traverse when the type isn't found.</returns>
    public static Traverse CreateWithType(string name)
    {
        Type? resolved = AccessTools.TypeByName(name);
        return resolved is null ? new Traverse() : new Traverse(resolved);
    }

    /// <summary>Get the current value.</summary>
    /// <returns>The value, or <c>null</c> for an empty traverse.</returns>
    public object? GetValue()
    {
        if (this.info is FieldInfo field)
            return field.GetValue(field.IsStatic ? null : this.root);
        if (this.info is PropertyInfo property)
            return property.GetValue(property.GetGetMethod(nonPublic: true)?.IsStatic == true ? null : this.root, this.parameters);
        if (this.method is not null)
            return this.method.Invoke(this.method.IsStatic ? null : this.root, this.parameters);
        if (this.root is null && this.type is not null)
            return this.type;
        return this.root;
    }

    /// <summary>Get the current value cast to <typeparamref name="T"/>.</summary>
    /// <typeparam name="T">The expected value type.</typeparam>
    /// <returns>The value, or <c>default</c> when the value is <c>null</c>.</returns>
    public T GetValue<T>()
    {
        object? value = this.GetValue();
        return value is null ? default! : (T)value;
    }

    /// <summary>Invoke the current method with the given arguments.</summary>
    /// <param name="arguments">The method arguments.</param>
    /// <returns>The method return value.</returns>
    /// <exception cref="Exception">The current traverse doesn't point at a method.</exception>
    public object? GetValue(params object?[] arguments)
    {
        if (this.method is null)
            throw new Exception("cannot get method value without method");
        return this.method.Invoke(this.method.IsStatic ? null : this.root, arguments);
    }

    /// <summary>Invoke the current method with the given arguments and cast the result.</summary>
    /// <typeparam name="T">The expected return type.</typeparam>
    /// <param name="arguments">The method arguments.</param>
    /// <returns>The method return value.</returns>
    /// <exception cref="Exception">The current traverse doesn't point at a method.</exception>
    public T GetValue<T>(params object?[] arguments)
    {
        if (this.method is null)
            throw new Exception("cannot get method value without method");
        object? value = this.method.Invoke(this.method.IsStatic ? null : this.root, arguments);
        return value is null ? default! : (T)value;
    }

    /// <summary>Set the current field or property value.</summary>
    /// <param name="value">The value to set.</param>
    /// <returns>This traverse.</returns>
    /// <exception cref="Exception">The current traverse points at a method.</exception>
    public Traverse SetValue(object? value)
    {
        if (this.info is FieldInfo field)
            field.SetValue(field.IsStatic ? null : this.root, value);
        if (this.info is PropertyInfo property)
            property.SetValue(property.GetSetMethod(nonPublic: true)?.IsStatic == true ? null : this.root, value, this.parameters);
        if (this.method is not null)
            throw new Exception("cannot set value of method " + HarmonyTargetFormatter.FormatPatchMethod(this.method));
        return this;
    }

    /// <summary>Get the declared type of the current field or property.</summary>
    /// <returns>The value type, or <c>null</c> for an empty traverse or a method.</returns>
    public Type? GetValueType()
    {
        if (this.info is FieldInfo field)
            return field.FieldType;
        if (this.info is PropertyInfo property)
            return property.PropertyType;
        return null;
    }

    /// <summary>Move to a nested type of the current type.</summary>
    /// <param name="name">The nested type name.</param>
    /// <returns>The nested type traverse, or an empty traverse when not found.</returns>
    public Traverse Type(string name)
    {
        if (name is null)
            throw new ArgumentNullException(nameof(name));

        (object? _, Type? currentType) = this.Resolve();
        if (currentType is null)
            return new Traverse();

        Type? nested = AccessTools.Inner(currentType, name);
        return nested is null ? new Traverse() : new Traverse(nested);
    }

    /// <summary>Move to a field of the current target.</summary>
    /// <param name="name">The field name.</param>
    /// <returns>The field traverse, or an empty traverse when not found.</returns>
    public Traverse Field(string name)
    {
        if (name is null)
            throw new ArgumentNullException(nameof(name));

        (object? targetRoot, Type? targetType) = this.Resolve();
        if (targetType is null)
            return new Traverse();

        FieldInfo? field = AccessTools.Field(targetType, name);
        if (field is null)
            return new Traverse();
        if (!field.IsStatic && targetRoot is null)
            return new Traverse();

        return new Traverse(field.IsStatic ? null : targetRoot, field.FieldType, field, null, null);
    }

    /// <summary>Move to a field of the current target with a typed result wrapper.</summary>
    /// <typeparam name="T">The field value type.</typeparam>
    /// <param name="name">The field name.</param>
    /// <returns>The typed field traverse.</returns>
    public Traverse<T> Field<T>(string name)
    {
        return new Traverse<T>(this.Field(name));
    }

    /// <summary>Get the names of all fields of the current type.</summary>
    /// <returns>The field names.</returns>
    public List<string> Fields()
    {
        return AccessTools.GetFieldNames(this.Resolve().Type);
    }

    /// <summary>Move to a property of the current target.</summary>
    /// <param name="name">The property name.</param>
    /// <param name="index">Optional index arguments for an indexer.</param>
    /// <returns>The property traverse, or an empty traverse when not found.</returns>
    public Traverse Property(string name, object?[]? index = null)
    {
        if (name is null)
            throw new ArgumentNullException(nameof(name));

        (object? targetRoot, Type? targetType) = this.Resolve();
        if (targetType is null)
            return new Traverse();

        PropertyInfo? property = AccessTools.Property(targetType, name);
        if (property is null)
            return new Traverse();

        MethodInfo? getter = property.GetGetMethod(nonPublic: true);
        MethodInfo? setter = property.GetSetMethod(nonPublic: true);
        bool isStatic = (getter ?? setter)?.IsStatic == true;
        if (!isStatic && targetRoot is null)
            return new Traverse();

        return new Traverse(isStatic ? null : targetRoot, property.PropertyType, property, null, index);
    }

    /// <summary>Move to a property of the current target with a typed result wrapper.</summary>
    /// <typeparam name="T">The property value type.</typeparam>
    /// <param name="name">The property name.</param>
    /// <param name="index">Optional index arguments for an indexer.</param>
    /// <returns>The typed property traverse.</returns>
    public Traverse<T> Property<T>(string name, object?[]? index = null)
    {
        return new Traverse<T>(this.Property(name, index));
    }

    /// <summary>Get the names of all properties of the current type.</summary>
    /// <returns>The property names.</returns>
    public List<string> Properties()
    {
        return AccessTools.GetPropertyNames(this.Resolve().Type);
    }

    /// <summary>Move to a method of the current target, selecting the overload from the runtime argument types.</summary>
    /// <param name="name">The method name.</param>
    /// <param name="arguments">The arguments that will be passed to the method.</param>
    /// <returns>The method traverse, or an empty traverse when not found.</returns>
    public Traverse Method(string name, params object?[] arguments)
    {
        if (name is null)
            throw new ArgumentNullException(nameof(name));

        (object? targetRoot, Type? targetType) = this.Resolve();
        if (targetType is null)
            return new Traverse();

        MethodInfo? found = FindMethod(targetType, name, paramTypes: null, arguments);
        if (found is null)
            return new Traverse();
        if (!found.IsStatic && targetRoot is null)
            return new Traverse();

        return new Traverse(found.IsStatic ? null : targetRoot, found.ReturnType, null, found, arguments);
    }

    /// <summary>Move to a method of the current target with explicit parameter types.</summary>
    /// <param name="name">The method name.</param>
    /// <param name="paramTypes">The parameter types of the overload.</param>
    /// <param name="arguments">The arguments that will be passed to the method.</param>
    /// <returns>The method traverse, or an empty traverse when not found.</returns>
    public Traverse Method(string name, Type[]? paramTypes, object?[]? arguments = null)
    {
        if (name is null)
            throw new ArgumentNullException(nameof(name));

        (object? targetRoot, Type? targetType) = this.Resolve();
        if (targetType is null)
            return new Traverse();

        MethodInfo? found = FindMethod(targetType, name, paramTypes, arguments);
        if (found is null)
            return new Traverse();
        if (!found.IsStatic && targetRoot is null)
            return new Traverse();

        return new Traverse(found.IsStatic ? null : targetRoot, found.ReturnType, null, found, arguments);
    }

    /// <summary>Get the names of all methods of the current type.</summary>
    /// <returns>The method names.</returns>
    public List<string> Methods()
    {
        return AccessTools.GetMethodNames(this.Resolve().Type);
    }

    /// <summary>Check whether the current traverse points at a field.</summary>
    /// <returns><c>true</c> if the current member is a field.</returns>
    public bool FieldExists()
    {
        return this.info is FieldInfo;
    }

    /// <summary>Check whether the current traverse points at a property.</summary>
    /// <returns><c>true</c> if the current member is a property.</returns>
    public bool PropertyExists()
    {
        return this.info is PropertyInfo;
    }

    /// <summary>Check whether the current traverse points at a method.</summary>
    /// <returns><c>true</c> if the current member is a method.</returns>
    public bool MethodExists()
    {
        return this.method is not null;
    }

    /// <summary>Check whether the current traverse has a type.</summary>
    /// <returns><c>true</c> if a type is available.</returns>
    public bool TypeExists()
    {
        return this.Resolve().Type is not null;
    }

    /// <summary>Iterate over all fields of a source object.</summary>
    /// <param name="source">The source object or type.</param>
    /// <param name="action">The action invoked for each field traverse.</param>
    public static void IterateFields(object source, Action<Traverse> action)
    {
        ArgumentNullException.ThrowIfNull(action);

        Traverse sourceTraverse = Create(source);
        foreach (string field in AccessTools.GetFieldNames(source))
            action(sourceTraverse.Field(field));
    }

    /// <summary>Iterate over corresponding fields of a source and target object.</summary>
    /// <param name="source">The source object or type.</param>
    /// <param name="target">The target object or type.</param>
    /// <param name="action">The action invoked for each source/target traverse pair.</param>
    public static void IterateFields(object source, object target, Action<Traverse, Traverse> action)
    {
        ArgumentNullException.ThrowIfNull(action);

        Traverse sourceTraverse = Create(source);
        Traverse targetTraverse = Create(target);
        foreach (string field in AccessTools.GetFieldNames(source))
            action(sourceTraverse.Field(field), targetTraverse.Field(field));
    }

    /// <summary>Iterate over corresponding fields of a source and target object, passing the field name.</summary>
    /// <param name="source">The source object or type.</param>
    /// <param name="target">The target object or type.</param>
    /// <param name="action">The action invoked for each field name and source/target traverse pair.</param>
    public static void IterateFields(object source, object target, Action<string, Traverse, Traverse> action)
    {
        ArgumentNullException.ThrowIfNull(action);

        Traverse sourceTraverse = Create(source);
        Traverse targetTraverse = Create(target);
        foreach (string field in AccessTools.GetFieldNames(source))
            action(field, sourceTraverse.Field(field), targetTraverse.Field(field));
    }

    /// <summary>Iterate over all properties of a source object.</summary>
    /// <param name="source">The source object or type.</param>
    /// <param name="action">The action invoked for each property traverse.</param>
    public static void IterateProperties(object source, Action<Traverse> action)
    {
        ArgumentNullException.ThrowIfNull(action);

        Traverse sourceTraverse = Create(source);
        foreach (string property in AccessTools.GetPropertyNames(source))
            action(sourceTraverse.Property(property));
    }

    /// <summary>Iterate over corresponding properties of a source and target object.</summary>
    /// <param name="source">The source object or type.</param>
    /// <param name="target">The target object or type.</param>
    /// <param name="action">The action invoked for each source/target traverse pair.</param>
    public static void IterateProperties(object source, object target, Action<Traverse, Traverse> action)
    {
        ArgumentNullException.ThrowIfNull(action);

        Traverse sourceTraverse = Create(source);
        Traverse targetTraverse = Create(target);
        foreach (string property in AccessTools.GetPropertyNames(source))
            action(sourceTraverse.Property(property), targetTraverse.Property(property));
    }

    /// <summary>Iterate over corresponding properties of a source and target object, passing the property name.</summary>
    /// <param name="source">The source object or type.</param>
    /// <param name="target">The target object or type.</param>
    /// <param name="action">The action invoked for each property name and source/target traverse pair.</param>
    public static void IterateProperties(object source, object target, Action<string, Traverse, Traverse> action)
    {
        ArgumentNullException.ThrowIfNull(action);

        Traverse sourceTraverse = Create(source);
        Traverse targetTraverse = Create(target);
        foreach (string property in AccessTools.GetPropertyNames(source))
            action(property, sourceTraverse.Property(property), targetTraverse.Property(property));
    }

    /// <summary>Get a string representation of the current value.</summary>
    /// <returns>The value string, or <c>"null"</c> when the value is <c>null</c>.</returns>
    public override string ToString()
    {
        return this.GetValue()?.ToString() ?? "null";
    }

    /// <summary>Resolve the target instance and type for a member access on this node.</summary>
    /// <returns>The target instance (or <c>null</c>) and the target type (or <c>null</c> for an empty traverse).</returns>
    private (object? Root, Type? Type) Resolve()
    {
        if (this.info is not null || this.method is not null)
        {
            object? value = this.GetValue();
            if (value is Type valueType)
                return (null, valueType);
            return (value, value?.GetType());
        }

        return (this.root, this.type);
    }

    /// <summary>Find a method by name and parameter types or runtime arguments, walking base types.</summary>
    /// <param name="type">The type to search.</param>
    /// <param name="name">The method name.</param>
    /// <param name="paramTypes">Explicit parameter types, or <c>null</c> to match by arguments.</param>
    /// <param name="arguments">The runtime arguments, or <c>null</c>.</param>
    /// <returns>The method, or <c>null</c> when not found.</returns>
    private static MethodInfo? FindMethod(Type type, string name, Type[]? paramTypes, object?[]? arguments)
    {
        if (paramTypes is not null)
        {
            MethodInfo? exact = AccessTools.Method(type, name, paramTypes);
            if (exact is not null)
                return exact;
        }

        Type? current = type;
        while (current is not null)
        {
            foreach (MethodInfo candidate in current.GetMethods(AccessTools.allDeclared))
            {
                if (candidate.Name != name || candidate.IsGenericMethodDefinition)
                    continue;
                if (MatchesArguments(candidate.GetParameters(), arguments))
                    return candidate;
            }
            current = current.BaseType;
        }

        return null;
    }

    /// <summary>Test whether method parameters accept the given runtime arguments.</summary>
    /// <param name="parameters">The method parameters.</param>
    /// <param name="arguments">The arguments, or <c>null</c> for an empty argument list.</param>
    /// <returns><c>true</c> if the arguments are compatible with the parameters.</returns>
    private static bool MatchesArguments(ParameterInfo[] parameters, object?[]? arguments)
    {
        int argumentCount = arguments?.Length ?? 0;
        if (parameters.Length != argumentCount)
            return false;

        for (int i = 0; i < parameters.Length; i++)
        {
            object? argument = arguments![i];
            Type parameterType = parameters[i].ParameterType;
            if (argument is null)
            {
                if (parameterType.IsValueType && Nullable.GetUnderlyingType(parameterType) is null)
                    return false;
            }
            else if (!parameterType.IsInstanceOfType(argument))
            {
                return false;
            }
        }

        return true;
    }
}
