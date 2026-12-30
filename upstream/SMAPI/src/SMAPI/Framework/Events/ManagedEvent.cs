using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using StardewModdingAPI.Events;
using StardewModdingAPI.Hosting;
using StardewModdingAPI.Internal;

namespace StardewModdingAPI.Framework.Events;

/// <summary>An event wrapper which intercepts and logs errors in handler code.</summary>
/// <typeparam name="TEventArgs">The event arguments type.</typeparam>
internal class ManagedEvent<TEventArgs> : IManagedEvent
{
    /*********
    ** Fields
    *********/
    /// <summary>The mod registry with which to identify mods.</summary>
    protected readonly ModRegistry ModRegistry;

    /// <summary>The underlying event handlers.</summary>
    private readonly List<ManagedEventHandler<TEventArgs>> Handlers = [];

    /// <summary>A cached snapshot of the <see cref="Handlers"/> sorted by event priority, or <c>null</c> to rebuild it next raise.</summary>
    private ManagedEventHandler<TEventArgs>[]? CachedHandlers = [];

    /// <summary>The total number of event handlers registered for this events, regardless of whether they're still registered.</summary>
    private int RegistrationIndex;

    /// <summary>Whether handlers were removed since the last raise.</summary>
    private bool HasRemovedHandlers;

    /// <summary>Whether any of the handlers have a custom priority.</summary>
    private bool HasPriorities;

    /// <summary>The profiler bucket for this event, cached on first profiled raise.</summary>
    private UpdateProfiler.EventStat? ProfileStat;

    /// <summary>Per-error-key throttle for repeated handler failures (independent of interleaving handlers/mods).</summary>
    private readonly ErrorThrottle ErrorLogThrottle = new(10_000);


    /*********
    ** Accessors
    *********/
    /// <inheritdoc />
    public string EventName { get; }

    /// <inheritdoc />
    public bool HasListeners { get; private set; }


    /*********
    ** Public methods
    *********/
    /// <summary>Construct an instance.</summary>
    /// <param name="eventName">A human-readable name for the event.</param>
    /// <param name="modRegistry">The mod registry with which to identify mods.</param>
    public ManagedEvent(string eventName, ModRegistry modRegistry)
    {
        this.EventName = eventName;
        this.ModRegistry = modRegistry;
    }

    /// <summary>Add an event handler.</summary>
    /// <param name="handler">The event handler.</param>
    /// <param name="mod">The mod which added the event handler.</param>
    public void Add(EventHandler<TEventArgs> handler, IModMetadata mod)
    {
        lock (this.Handlers)
        {
            EventPriority priority = handler.Method.GetCustomAttribute<EventPriorityAttribute>()?.Priority ?? EventPriority.Normal;
            var managedHandler = new ManagedEventHandler<TEventArgs>(handler, this.RegistrationIndex++, priority, mod);

            this.Handlers.Add(managedHandler);
            this.CachedHandlers = null;
            this.HasListeners = true;
            this.HasPriorities |= priority != EventPriority.Normal;
        }
    }

    /// <summary>Remove an event handler.</summary>
    /// <param name="handler">The event handler.</param>
    public void Remove(EventHandler<TEventArgs> handler)
    {
        lock (this.Handlers)
        {
            // match C# events: if a handler is listed multiple times, remove the last one added
            for (int i = this.Handlers.Count - 1; i >= 0; i--)
            {
                if (this.Handlers[i].Handler != handler)
                    continue;

                this.Handlers.RemoveAt(i);
                this.CachedHandlers = null;
                this.HasListeners = this.Handlers.Count != 0;
                this.HasRemovedHandlers = true;
                break;
            }
        }
    }

    /// <summary>Raise the event and notify all handlers.</summary>
    /// <param name="args">The event arguments to pass.</param>
    public void Raise(TEventArgs args)
    {
        // skip if no handlers
        if (this.Handlers.Count == 0)
            return;

        // raise event
        bool profile = UpdateProfiler.Enabled;
        long profileStart = profile ? Stopwatch.GetTimestamp() : 0;
        long handlerTicks = 0;
        long loadingProgressTicks = 0;
        ManagedEventHandler<TEventArgs>[] handlers = this.GetHandlers();
        bool loadingActive = LoadingProgress.ActiveCached;
        for (int i = 0; i < handlers.Length; i++)
        {
            ManagedEventHandler<TEventArgs> handler = handlers[i];
            if (loadingActive)
            {
                long loadingProgressStart = profile ? Stopwatch.GetTimestamp() : 0;
                LoadingProgress.Event(this.EventName, i + 1, handlers.Length, handler.SourceMod?.DisplayName);
                if (profile)
                    loadingProgressTicks += Stopwatch.GetTimestamp() - loadingProgressStart;
            }
            Context.HeuristicModsRunningCode.Push(handler.SourceMod!);

            long handlerStart = profile ? Stopwatch.GetTimestamp() : 0;
            try
            {
                handler.Handler(null, args);
            }
            catch (Exception ex)
            {
                this.LogError(handler, ex);
            }
            finally
            {
                if (profile)
                {
                    long handlerElapsed = Stopwatch.GetTimestamp() - handlerStart;
                    handlerTicks += handlerElapsed;
                    UpdateProfiler.RecordHandler(this.EventName, handler.SourceMod?.Manifest?.UniqueID, handlerElapsed);
                }
                Context.HeuristicModsRunningCode.TryPop(out _);
            }
        }
        if (profile)
            this.CompleteProfile(profileStart, handlers.Length, handlerTicks, loadingProgressTicks);
    }

    /// <summary>Raise the event and notify all handlers.</summary>
    /// <param name="invoke">Invoke an event handler. This receives the mod which registered the handler, and should invoke the callback with the event arguments to pass it.</param>
    public void Raise(Action<IModMetadata, Action<TEventArgs>> invoke)
    {
        // skip if no handlers
        if (this.Handlers.Count == 0)
            return;

        // raise event
        bool profile = UpdateProfiler.Enabled;
        long profileStart = profile ? Stopwatch.GetTimestamp() : 0;
        long handlerTicks = 0;
        ManagedEventHandler<TEventArgs>[] handlers = this.GetHandlers();
        foreach (ManagedEventHandler<TEventArgs> handler in handlers)
        {
            Context.HeuristicModsRunningCode.Push(handler.SourceMod!);

            long handlerStart = profile ? Stopwatch.GetTimestamp() : 0;
            try
            {
                invoke(handler.SourceMod, args => handler.Handler(null, args));
            }
            catch (Exception ex)
            {
                this.LogError(handler, ex);
            }
            finally
            {
                if (profile)
                {
                    long handlerElapsed = Stopwatch.GetTimestamp() - handlerStart;
                    handlerTicks += handlerElapsed;
                    UpdateProfiler.RecordHandler(this.EventName, handler.SourceMod?.Manifest?.UniqueID, handlerElapsed);
                }
                Context.HeuristicModsRunningCode.TryPop(out _);
            }
        }
        if (profile)
            this.CompleteProfile(profileStart, handlers.Length, handlerTicks, 0);
    }


    /*********
    ** Private methods
    *********/
    /// <summary>Record a profiled event raise into the global and per-event buckets.</summary>
    /// <param name="profileStart">The raise start timestamp.</param>
    /// <param name="handlerCount">The number of handlers invoked.</param>
    /// <param name="handlerTicks">Time spent inside handler delegates.</param>
    /// <param name="loadingProgressTicks">Time spent in <c>LoadingProgress.Event</c>.</param>
    private void CompleteProfile(long profileStart, int handlerCount, long handlerTicks, long loadingProgressTicks)
    {
        long elapsed = Stopwatch.GetTimestamp() - profileStart;
        UpdateProfiler.EventStat stat = this.ProfileStat ??= UpdateProfiler.GetEventStat(this.EventName);
        if (handlerTicks != 0)
            UpdateProfiler.AddTicks(UpdateProfileSlot.EventHandlers, handlerTicks);
        if (loadingProgressTicks != 0)
            UpdateProfiler.AddTicks(UpdateProfileSlot.EventLoadingProgress, loadingProgressTicks);
        UpdateProfiler.EndEvent(stat, elapsed, handlerCount, handlerTicks, loadingProgressTicks);
    }

    /// <summary>Minimum interval between repeated log entries for the same mod error.</summary>
    private const int RepeatedErrorLogIntervalMs = 10_000;

    /// <summary>Log an exception from an event handler, throttling identical repeated failures.</summary>
    /// <param name="handler">The event handler instance.</param>
    /// <param name="ex">The exception that was raised.</param>
    private void LogError(ManagedEventHandler<TEventArgs> handler, Exception ex)
    {
        string errorKey = $"{handler.SourceMod?.Manifest?.UniqueID}|{ex.GetType().FullName}|{ex.Message}";

        // A handler that fails identically every tick (e.g. an outdated mod calling a method missing from the
        // game) would otherwise pay for a full stack-trace format + log write on every frame. Throttle per
        // (mod + error) key so two alternately failing handlers can't bypass the window, and count the rest.
        if (!this.ErrorLogThrottle.ShouldLog(errorKey, out int suppressed))
            return;

        string suppressedText = suppressed > 0
            ? $" (same error repeated {suppressed} more time(s) in the last {RepeatedErrorLogIntervalMs / 1000}s; identical repeats are throttled)"
            : "";
        handler.SourceMod.LogAsMod($"This mod failed in the {this.EventName} event. Technical details{suppressedText}: \n{ex.GetLogSummary()}", LogLevel.Error);
    }

    /// <summary>Get cached copy of the sorted handlers to invoke.</summary>
    /// <remarks>This returns the handlers sorted by priority, and allows iterating the list even if a mod adds/removes handlers while handling it. This is debounced when requested to avoid repeatedly sorting when handlers are added/removed.</remarks>
    private ManagedEventHandler<TEventArgs>[] GetHandlers()
    {
        ManagedEventHandler<TEventArgs>[]? handlers = this.CachedHandlers;

        if (handlers == null)
        {
            lock (this.Handlers)
            {
                // recheck priorities
                if (this.HasRemovedHandlers)
                    this.HasPriorities = this.Handlers.Any(p => p.Priority != EventPriority.Normal);

                // sort by priority if needed
                if (this.HasPriorities)
                    this.Handlers.Sort();

                // update cache
                this.CachedHandlers = handlers = this.Handlers.ToArray();
                this.HasRemovedHandlers = false;
            }
        }

        return handlers;
    }
}
