using System;
using System.Collections.Generic;

namespace StardewModdingAPI.Hosting;

/// <summary>Registry of build-time generated interface proxy factories used to satisfy <c>GetApi&lt;T&gt;</c> calls in no-JIT builds without runtime code generation.</summary>
/// <remarks>
/// The offline baker scans every <c>GetApi&lt;T&gt;</c> call site in baked mods (and SMAPI itself, such as
/// <c>IGenericModConfigMenuApi</c>) and generates one proxy class per interface which forwards members to the
/// wrapped API object. The generated catalog registers a factory for each proxy during startup through
/// <see cref="Register"/> (for example from <see cref="IBakedProxyProvider.RegisterInterfaceProxies"/>).
/// </remarks>
public static class BakedApiProxyRegistry
{
    /*********
    ** Fields
    *********/
    /// <summary>Synchronizes access to <see cref="Factories"/>.</summary>
    private static readonly object Sync = new();

    /// <summary>The proxy factories indexed by the public interface type they implement.</summary>
    private static readonly Dictionary<Type, Func<object, string, string, object?>> Factories = new();


    /*********
    ** Accessors
    *********/
    /// <summary>The number of registered interface proxy factories.</summary>
    public static int Count
    {
        get
        {
            lock (Sync)
                return Factories.Count;
        }
    }


    /*********
    ** Public methods
    *********/
    /// <summary>Register the generated proxy factory for an interface type.</summary>
    /// <param name="interfaceType">The public interface type implemented by the proxy.</param>
    /// <param name="factory">Creates a proxy from <c>(instance, sourceModId, targetModId)</c>, or returns <c>null</c> when the instance can't be proxied.</param>
    /// <exception cref="ArgumentNullException">The <paramref name="interfaceType"/> or <paramref name="factory"/> is <c>null</c>.</exception>
    /// <exception cref="ArgumentException">The <paramref name="interfaceType"/> isn't an interface.</exception>
    public static void Register(Type interfaceType, Func<object, string, string, object?> factory)
    {
        ArgumentNullException.ThrowIfNull(interfaceType);
        ArgumentNullException.ThrowIfNull(factory);
        if (!interfaceType.IsInterface)
            throw new ArgumentException($"The type '{interfaceType.FullName}' must be an interface.", nameof(interfaceType));

        lock (Sync)
            Factories[interfaceType] = factory;
    }

    /// <summary>Try to create a registered proxy for the given interface.</summary>
    /// <typeparam name="TInterface">The interface through which to access the API.</typeparam>
    /// <param name="instance">The API instance to wrap.</param>
    /// <param name="sourceModId">The unique ID of the mod consuming the API.</param>
    /// <param name="targetModId">The unique ID of the mod providing the API.</param>
    /// <param name="proxy">The created proxy, or <c>null</c> if no factory is registered or it returned an incompatible instance.</param>
    /// <returns>Returns <c>true</c> if a proxy was created; else <c>false</c>.</returns>
    /// <exception cref="ArgumentNullException">The <paramref name="instance"/> is <c>null</c>.</exception>
    public static bool TryCreate<TInterface>(object instance, string sourceModId, string targetModId, out TInterface? proxy)
        where TInterface : class
    {
        ArgumentNullException.ThrowIfNull(instance);

        Func<object, string, string, object?>? factory;
        lock (Sync)
            Factories.TryGetValue(typeof(TInterface), out factory);

        if (factory is not null)
        {
            proxy = factory(instance, sourceModId, targetModId) as TInterface;
            return proxy is not null;
        }

        proxy = null;
        return false;
    }

    /// <summary>Remove all registered proxy factories (intended for tests and repeated host initialization).</summary>
    public static void Clear()
    {
        lock (Sync)
            Factories.Clear();
    }
}
