using System;
using System.Collections.Generic;
using System.Reflection;

namespace HarmonyLib;

/// <content>Field reference delegate accessors.</content>
public static partial class AccessTools
{
    private const string NoFieldRefMessage = "Direct ref-returning field access is not available in the Switch no-JIT build; use the delegate-returning FieldRefAccess/StaticFieldRefAccess overloads instead.";

    /// <summary>Delegate that returns a writable reference to a static field.</summary>
    public delegate ref F FieldRef<F>();

    /// <summary>Delegate that returns a writable reference to an instance (or static) field for a given instance.</summary>
    public delegate ref F FieldRef<in T, F>(T instance);

    /// <summary>Delegate that returns a writable reference to a field of a struct.</summary>
    public delegate ref F StructFieldRef<T, F>(ref T instance) where T : struct;

    /// <summary>Creates a field reference delegate for an instance field of a class (or a static field) by field name.</summary>
    public static FieldRef<T, F> FieldRefAccess<T, F>(string fieldName)
    {
        FieldInfo field = RequireField(typeof(T), fieldName);
        return new FieldRefHolder<T, F>(field).GetRef;
    }

    /// <summary>Not available in the no-JIT build: returning a direct reference to a reflected field requires code generation.</summary>
    /// <exception cref="NotSupportedException">Always thrown.</exception>
    public static ref F FieldRefAccess<T, F>(T instance, string fieldName) => throw new NotSupportedException(NoFieldRefMessage);

    /// <summary>Creates a field reference delegate for an instance or static field of a type.</summary>
    public static FieldRef<object, F> FieldRefAccess<F>(Type type, string fieldName)
    {
        ArgumentNullException.ThrowIfNull(type);
        FieldInfo field = RequireField(type, fieldName);
        return new FieldRefHolder<object, F>(field).GetRef;
    }

    /// <summary>Creates a field reference delegate for an instance or static field given as <c>TypeFullName:FieldName</c>.</summary>
    public static FieldRef<object, F> FieldRefAccess<F>(string typeColonName)
    {
        FieldInfo field = Field(typeColonName) ?? throw new MissingFieldException(typeColonName);
        return new FieldRefHolder<object, F>(field).GetRef;
    }

    /// <summary>Creates a field reference delegate for an instance or static field described by a <see cref="FieldInfo"/>.</summary>
    public static FieldRef<T, F> FieldRefAccess<T, F>(FieldInfo fieldInfo)
    {
        ArgumentNullException.ThrowIfNull(fieldInfo);
        return new FieldRefHolder<T, F>(fieldInfo).GetRef;
    }

    /// <summary>Not available in the no-JIT build: returning a direct reference to a reflected field requires code generation.</summary>
    /// <exception cref="NotSupportedException">Always thrown.</exception>
    public static ref F FieldRefAccess<T, F>(T instance, FieldInfo fieldInfo) => throw new NotSupportedException(NoFieldRefMessage);

    /// <summary>Not available in the no-JIT build: returning a direct reference to a reflected struct field requires code generation.</summary>
    /// <exception cref="NotSupportedException">Always thrown.</exception>
    public static StructFieldRef<T, F> StructFieldRefAccess<T, F>(string fieldName) where T : struct => throw new NotSupportedException(NoFieldRefMessage);

    /// <summary>Not available in the no-JIT build: returning a direct reference to a reflected struct field requires code generation.</summary>
    /// <exception cref="NotSupportedException">Always thrown.</exception>
    public static ref F StructFieldRefAccess<T, F>(ref T instance, string fieldName) where T : struct => throw new NotSupportedException(NoFieldRefMessage);

    /// <summary>Not available in the no-JIT build: returning a direct reference to a reflected struct field requires code generation.</summary>
    /// <exception cref="NotSupportedException">Always thrown.</exception>
    public static StructFieldRef<T, F> StructFieldRefAccess<T, F>(FieldInfo fieldInfo) where T : struct => throw new NotSupportedException(NoFieldRefMessage);

    /// <summary>Not available in the no-JIT build: returning a direct reference to a reflected struct field requires code generation.</summary>
    /// <exception cref="NotSupportedException">Always thrown.</exception>
    public static ref F StructFieldRefAccess<T, F>(ref T instance, FieldInfo fieldInfo) where T : struct => throw new NotSupportedException(NoFieldRefMessage);

    /// <summary>Not available in the no-JIT build: returning a direct reference to a reflected static field requires code generation.</summary>
    /// <exception cref="NotSupportedException">Always thrown.</exception>
    public static ref F StaticFieldRefAccess<T, F>(string fieldName) => throw new NotSupportedException(NoFieldRefMessage);

    /// <summary>Not available in the no-JIT build: returning a direct reference to a reflected static field requires code generation.</summary>
    /// <exception cref="NotSupportedException">Always thrown.</exception>
    public static ref F StaticFieldRefAccess<F>(Type type, string fieldName) => throw new NotSupportedException(NoFieldRefMessage);

    /// <summary>Not available in the no-JIT build: returning a direct reference to a reflected static field requires code generation.</summary>
    /// <exception cref="NotSupportedException">Always thrown.</exception>
    public static ref F StaticFieldRefAccess<F>(string typeColonName) => throw new NotSupportedException(NoFieldRefMessage);

    /// <summary>Not available in the no-JIT build: returning a direct reference to a reflected static field requires code generation.</summary>
    /// <exception cref="NotSupportedException">Always thrown.</exception>
    public static ref F StaticFieldRefAccess<T, F>(FieldInfo fieldInfo) => throw new NotSupportedException(NoFieldRefMessage);

    /// <summary>Creates a field reference delegate for a static field described by a <see cref="FieldInfo"/>.</summary>
    public static FieldRef<F> StaticFieldRefAccess<F>(FieldInfo fieldInfo)
    {
        ArgumentNullException.ThrowIfNull(fieldInfo);
        if (!fieldInfo.IsStatic)
            throw new ArgumentException("The field must be static.", nameof(fieldInfo));
        return new StaticFieldRefHolder<F>(fieldInfo).GetRef;
    }

    private static FieldInfo RequireField(Type type, string fieldName)
    {
        ArgumentNullException.ThrowIfNull(fieldName);
        return Field(type, fieldName) ?? throw new MissingFieldException(type.FullName, fieldName);
    }

    // A ref-returning delegate cannot point into an arbitrary reflected object without IL code generation. Instead
    // each delegate owns a holder cell that is refreshed from the field on every read, and pending writes made
    // through the returned ref are flushed back to the field on the next access (for the previous instance, if
    // the delegate is shared between instances).
    private sealed class FieldRefHolder<T, F>
    {
        private readonly FieldInfo field;
        private T? lastInstance;
        private bool hasInstance;
        private F value = default!;
        private F lastSeen = default!;
        private bool initialized;

        public FieldRefHolder(FieldInfo field) => this.field = field;

        public ref F GetRef(T instance)
        {
            object? target;
            if (field.IsStatic)
            {
                target = null;
            }
            else
            {
                if (!hasInstance || !EqualityComparer<T>.Default.Equals(lastInstance!, instance))
                {
                    Flush();
                    lastInstance = instance;
                    hasInstance = true;
                    initialized = false;
                }
                target = lastInstance;
            }

            if (initialized && !EqualityComparer<F>.Default.Equals(value, lastSeen))
                field.SetValue(target, value);

            object? raw = field.GetValue(target);
            value = raw is null ? default! : (F)raw;
            lastSeen = value;
            initialized = true;
            return ref value;
        }

        private void Flush()
        {
            if (hasInstance && initialized && !EqualityComparer<F>.Default.Equals(value, lastSeen))
                field.SetValue(field.IsStatic ? null : lastInstance, value);
            initialized = false;
        }
    }

    private sealed class StaticFieldRefHolder<F>
    {
        private readonly FieldInfo field;
        private F value = default!;
        private F lastSeen = default!;
        private bool initialized;

        public StaticFieldRefHolder(FieldInfo field) => this.field = field;

        public ref F GetRef()
        {
            if (initialized && !EqualityComparer<F>.Default.Equals(value, lastSeen))
                field.SetValue(null, value);

            object? raw = field.GetValue(null);
            value = raw is null ? default! : (F)raw;
            lastSeen = value;
            initialized = true;
            return ref value;
        }
    }
}
