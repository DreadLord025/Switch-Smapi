using System;
using System.Reflection;

namespace StardewModdingAPI.Framework.Reflection;

/// <summary>A property obtained through reflection.</summary>
/// <typeparam name="TValue">The property value type.</typeparam>
internal class ReflectedProperty<TValue> : IReflectedProperty<TValue>
{
    /*********
    ** Fields
    *********/
    /// <summary>The display name shown in error messages.</summary>
    private readonly string DisplayName;

#if !SMAPI_NO_JIT
    /// <summary>The underlying property getter.</summary>
    private readonly Func<TValue>? GetMethod;

    /// <summary>The underlying property setter.</summary>
    private readonly Action<TValue>? SetMethod;
#endif

    /// <summary>The target object instance for the property, or <c>null</c> for a static property (used by the reflection fallback).</summary>
    private readonly object? Target;


    /*********
    ** Accessors
    *********/
    /// <inheritdoc />
    public PropertyInfo PropertyInfo { get; }


    /*********
    ** Public methods
    *********/
    /// <summary>Construct an instance.</summary>
    /// <param name="parentType">The type that has the property.</param>
    /// <param name="obj">The object that has the instance property, or <c>null</c> for a static property.</param>
    /// <param name="property">The reflection metadata.</param>
    /// <param name="isStatic">Whether the property is static.</param>
    /// <exception cref="ArgumentNullException">The <paramref name="parentType"/> or <paramref name="property"/> is null.</exception>
    /// <exception cref="ArgumentException">The <paramref name="obj"/> is null for a non-static property, or not null for a static property.</exception>
    public ReflectedProperty(Type parentType, object? obj, PropertyInfo property, bool isStatic)
    {
        // validate input
        if (parentType == null)
            throw new ArgumentNullException(nameof(parentType));
        if (property == null)
            throw new ArgumentNullException(nameof(property));

        // validate static
        if (isStatic && obj != null)
            throw new ArgumentException("A static property cannot have an object instance.");
        if (!isStatic && obj == null)
            throw new ArgumentException("A non-static property must have an object instance.");


        this.DisplayName = $"{parentType.FullName}::{property.Name}";
        this.PropertyInfo = property;
        this.Target = obj;

#if !SMAPI_NO_JIT
        // prefer strongly-typed delegates where supported; fall back to PropertyInfo reflection if
        // a delegate can't be created (for example inherited or value-type edge cases under AOT)
        if (this.PropertyInfo.GetMethod != null)
        {
            try
            {
                this.GetMethod = (Func<TValue>)Delegate.CreateDelegate(typeof(Func<TValue>), obj, this.PropertyInfo.GetMethod);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
            {
                this.GetMethod = null;
            }
        }
        if (this.PropertyInfo.SetMethod != null)
        {
            try
            {
                this.SetMethod = (Action<TValue>)Delegate.CreateDelegate(typeof(Action<TValue>), obj, this.PropertyInfo.SetMethod);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
            {
                this.SetMethod = null;
            }
        }
#endif
    }

    /// <inheritdoc />
    public TValue GetValue()
    {
        if (this.PropertyInfo.GetMethod == null)
            throw new InvalidOperationException($"The {this.DisplayName} property has no get method.");

        try
        {
#if !SMAPI_NO_JIT
            return this.GetMethod != null
                ? this.GetMethod()
                : (TValue)this.PropertyInfo.GetValue(this.PropertyInfo.GetMethod.IsStatic ? null : this.Target)!;
#else
            return (TValue)this.PropertyInfo.GetValue(this.PropertyInfo.GetMethod.IsStatic ? null : this.Target)!;
#endif
        }
        catch (InvalidCastException)
        {
            throw new InvalidCastException($"Can't convert the {this.DisplayName} property from {this.PropertyInfo.PropertyType.FullName} to {typeof(TValue).FullName}.");
        }
        catch (Exception ex)
        {
            throw new Exception($"Couldn't get the value of the {this.DisplayName} property", ex);
        }
    }

    /// <inheritdoc />
    public void SetValue(TValue value)
    {
        if (this.PropertyInfo.SetMethod == null)
            throw new InvalidOperationException($"The {this.DisplayName} property has no set method.");

        try
        {
#if !SMAPI_NO_JIT
            if (this.SetMethod != null)
                this.SetMethod(value);
            else
                this.PropertyInfo.SetValue(this.PropertyInfo.SetMethod.IsStatic ? null : this.Target, value);
#else
            this.PropertyInfo.SetValue(this.PropertyInfo.SetMethod.IsStatic ? null : this.Target, value);
#endif
        }
        catch (InvalidCastException)
        {
            throw new InvalidCastException($"Can't assign the {this.DisplayName} property a {typeof(TValue).FullName} value, must be compatible with {this.PropertyInfo.PropertyType.FullName}.");
        }
        catch (Exception ex)
        {
            throw new Exception($"Couldn't set the value of the {this.DisplayName} property", ex);
        }
    }
}
