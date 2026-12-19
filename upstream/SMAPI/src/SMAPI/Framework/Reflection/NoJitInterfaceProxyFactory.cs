#if SMAPI_NO_JIT
using System;
using StardewModdingAPI.Hosting;

namespace StardewModdingAPI.Framework.Reflection;

/// <summary>An AOT-safe <see cref="IInterfaceProxyFactory"/> which only resolves direct implementation casts and build-time generated proxies registered in <see cref="BakedApiProxyRegistry"/>.</summary>
/// <remarks>The default desktop proxy factory emits a dynamic proxy assembly at runtime, which isn't supported on a no-JIT runtime.</remarks>
internal sealed class NoJitInterfaceProxyFactory : IInterfaceProxyFactory
{
    /*********
    ** Fields
    *********/
    /// <summary>Encapsulates monitoring and logging.</summary>
    private readonly IMonitor Monitor;


    /*********
    ** Public methods
    *********/
    /// <summary>Construct an instance.</summary>
    /// <param name="monitor">Encapsulates monitoring and logging.</param>
    /// <exception cref="ArgumentNullException">The <paramref name="monitor"/> is <c>null</c>.</exception>
    public NoJitInterfaceProxyFactory(IMonitor monitor)
    {
        ArgumentNullException.ThrowIfNull(monitor);
        this.Monitor = monitor;
    }

    /// <inheritdoc />
    public TInterface CreateProxy<TInterface>(object instance, string sourceModId, string targetModId)
        where TInterface : class
    {
        ArgumentNullException.ThrowIfNull(instance);

        // direct cast covers mods which return an instance implementing the consumer's interface
        if (instance is TInterface direct)
            return direct;

        // build-time generated proxy
        if (BakedApiProxyRegistry.TryCreate(instance, sourceModId, targetModId, out TInterface? proxy))
            return proxy!;

        // clear diagnostic instead of a runtime TypeLoadException/PlatformNotSupportedException
        this.Monitor.Log(
            $"Can't map the API from mod '{targetModId}' to interface '{typeof(TInterface).FullName}' for mod '{sourceModId}': no baked proxy was generated for that interface and runtime proxy generation is disabled in this no-JIT build.",
            LogLevel.Warn
        );
        return null!;
    }
}
#endif
