using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace StardewModdingAPI.Framework;

/// <summary>Slot identifiers for <see cref="UpdateProfiler"/>.</summary>
internal static class UpdateProfileSlot
{
    public const int OpiTotal = 0;
    public const int OpiPre = 1;
    public const int OpiCommands = 2;
    public const int OpiInput = 3;
    public const int OpiSpecial = 4;
    public const int WatchUpdate = 5;
    public const int WatchSnapshot = 6;
    public const int WatchReset = 7;
    public const int PreSave = 8;
    public const int PreWindow = 9;
    public const int PreInput = 10;
    public const int PreMenu = 11;
    public const int PreWorld = 12;
    public const int PreGame = 13;
    public const int TickPre = 14;
    public const int ApplyOverrides = 15;
    public const int GameUpdate = 16;
    public const int TickPost = 17;
    public const int OpiTail = 18;
    public const int OgTotal = 19;
    public const int OgPre = 20;
    public const int OgPost = 21;
    public const int RunnerOuterPre = 22;
    public const int RunnerOuterPost = 23;
    public const int SGameTotal = 24;
    public const int EventRaise = 25;
    public const int EventHandlers = 26;
    public const int EventLoadingProgress = 27;
    public const int GamePadsEstimate = 28;
    public const int Count = 29;
}

/// <summary>
/// Runtime-gated, allocation-free profiler for the per-update SMAPI pipeline
/// (<c>SGameRunner.Update</c> -&gt; <c>SCore.OnGameUpdating</c> -&gt; <c>SGame.Update</c> -&gt;
/// <c>SCore.OnPlayerInstanceUpdating</c> -&gt; event raises). Enabled by the environment variable
/// <c>STARDEWMAPI_SMAPI_PROFILE=1</c> (any value except empty/<c>0</c>); when disabled every probe is
/// a static flag check. Prints two diagnostic lines per second to stdout (the launcher log):
/// <c>smapi-profile:</c> (per-slot totals in microseconds over the window, <c>ticks</c> = Updates)
/// and <c>smapi-profile-events:</c> (top events by total raise time: <c>r</c>=raises,
/// <c>h</c>=handler invocations, <c>us</c>=raise time incl. handlers, <c>hus</c>=handler time,
/// <c>lp</c>=time in <c>LoadingProgress.Event</c>). The per-second print itself runs after the
/// <c>runner.post</c> slot is recorded, so it is not charged to any slot.
/// </summary>
internal static class UpdateProfiler
{
    public const string ProfileEnvVar = "STARDEWMAPI_SMAPI_PROFILE";

    public static readonly bool Enabled = IsEnabled();

    private static readonly long[] Totals = new long[UpdateProfileSlot.Count];
    private static readonly long[] Max = new long[UpdateProfileSlot.Count];
    private static readonly Dictionary<string, EventStat> Events = new(StringComparer.Ordinal);
    private static readonly List<EventStat> EventScratch = new();
    private static readonly Dictionary<string, HandlerStat> Handlers = new(StringComparer.Ordinal);
    private static readonly List<HandlerStat> HandlerScratch = new();
    private static readonly StringBuilder Line = new(1024);

    private static long WindowStart;
    private static int WindowTicks;
    private static int WindowGc0;
    private static int WindowGc1;
    private static int WindowGc2;

    private static long RunnerEnterTs;
    private static long SGameEnterTs;
    private static long SGameExitTs;
    private static bool RunnerEnterPending;

    private static bool IsEnabled()
    {
        string? value = Environment.GetEnvironmentVariable(ProfileEnvVar);
        bool enabled = !string.IsNullOrEmpty(value) && value != "0";
        if (enabled)
            TryWriteLine($"smapi-profile: enabled ({ProfileEnvVar}={value})");
        return enabled;
    }

    /// <summary>Write a diagnostic line to the console; a failing/closed launcher log must never break the update/draw loop.</summary>
    private static void TryWriteLine(string line)
    {
        try
        {
            Console.WriteLine(line);
        }
        catch
        {
            // diagnostics are best-effort
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static long Begin()
    {
        return Enabled ? Stopwatch.GetTimestamp() : 0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void End(int slot, long startTs)
    {
        if (Enabled)
            Add(slot, Stopwatch.GetTimestamp() - startTs);
    }

    /// <summary>Add elapsed ticks directly to a slot (for hot paths that only probe when <see cref="Enabled"/>).</summary>
    /// <param name="slot">The slot identifier.</param>
    /// <param name="elapsedTicks">The elapsed stopwatch ticks.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void AddTicks(int slot, long elapsedTicks)
    {
        if (elapsedTicks < 0)
            elapsedTicks = 0;
        Totals[slot] += elapsedTicks;
        if (elapsedTicks > Max[slot])
            Max[slot] = elapsedTicks;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Add(int slot, long elapsedTicks)
    {
        AddTicks(slot, elapsedTicks);
    }

    /// <summary>Get (or create) the per-event statistics bucket for an event. Call only when <see cref="Enabled"/> is true.</summary>
    /// <param name="eventName">The human-readable event name.</param>
    public static EventStat GetEventStat(string eventName)
    {
        if (!Events.TryGetValue(eventName, out EventStat? stat))
            Events[eventName] = stat = new EventStat(eventName);
        return stat;
    }

    /// <summary>Record a completed event raise into the per-event bucket and the global raise slot.</summary>
    /// <param name="stat">The event bucket.</param>
    /// <param name="elapsedTicks">Total raise time.</param>
    /// <param name="handlerCount">Number of handlers invoked.</param>
    /// <param name="handlerTicks">Time spent inside handler delegates.</param>
    /// <param name="loadingProgressTicks">Time spent in <c>LoadingProgress.Event</c>.</param>
    public static void EndEvent(EventStat stat, long elapsedTicks, int handlerCount, long handlerTicks, long loadingProgressTicks)
    {
        if (elapsedTicks < 0)
            elapsedTicks = 0;
        Totals[UpdateProfileSlot.EventRaise] += elapsedTicks;
        if (elapsedTicks > Max[UpdateProfileSlot.EventRaise])
            Max[UpdateProfileSlot.EventRaise] = elapsedTicks;
        stat.Raises++;
        stat.Handlers += handlerCount;
        stat.Ticks += elapsedTicks;
        stat.HandlerTicks += handlerTicks;
        stat.LoadingProgressTicks += loadingProgressTicks;
    }

    /// <summary>Record one mod event handler invocation into the per-(event, mod) bucket. Diagnostic only.</summary>
    public static void RecordHandler(string eventName, string? modId, long elapsedTicks)
    {
        string key = string.Concat(eventName, " | ", modId ?? "?");
        if (!Handlers.TryGetValue(key, out HandlerStat? stat))
            Handlers[key] = stat = new HandlerStat(eventName, modId ?? "?");
        stat.Calls++;
        stat.Ticks += elapsedTicks;
    }

    /// <summary>Record the entry of <c>SGameRunner.Update</c> (the outer GameRunner.Update wrapper).</summary>
    public static void RunnerEnter()
    {
        if (!Enabled)
            return;
        RunnerEnterTs = Stopwatch.GetTimestamp();
        SGameExitTs = RunnerEnterTs;
        RunnerEnterPending = true;
    }

    /// <summary>Record the entry of <c>SGame.Update</c>; adds the time since <see cref="RunnerEnter"/> to <see cref="UpdateProfileSlot.RunnerOuterPre"/>.</summary>
    public static void SGameEnter()
    {
        if (!Enabled)
            return;
        long now = Stopwatch.GetTimestamp();
        if (RunnerEnterPending)
        {
            // only the first game instance per GameRunner.Update: in split-screen later instances would otherwise charge the previous instance's time
            Add(UpdateProfileSlot.RunnerOuterPre, now - RunnerEnterTs);
            RunnerEnterPending = false;
        }
        SGameEnterTs = now;
    }

    /// <summary>Record the exit of <c>SGame.Update</c>; adds the SGame.Update body time to <see cref="UpdateProfileSlot.SGameTotal"/>.</summary>
    public static void SGameExit()
    {
        if (!Enabled)
            return;
        long now = Stopwatch.GetTimestamp();
        Add(UpdateProfileSlot.SGameTotal, now - SGameEnterTs);
        SGameExitTs = now;
    }

    /// <summary>Record the exit of <c>SGameRunner.Update</c>; adds the time since <see cref="SGameExit"/> to <see cref="UpdateProfileSlot.RunnerOuterPost"/> and flushes the window once per second.</summary>
    public static void RunnerExit()
    {
        if (!Enabled)
            return;
        long now = Stopwatch.GetTimestamp();
        Add(UpdateProfileSlot.RunnerOuterPost, now - SGameExitTs);
        RunnerEnterPending = false;
        WindowTicks++;

        if (WindowStart == 0)
        {
            WindowStart = now;
            WindowGc0 = GC.CollectionCount(0);
            WindowGc1 = GC.CollectionCount(1);
            WindowGc2 = GC.CollectionCount(2);
            return;
        }
        if (now - WindowStart >= Stopwatch.Frequency)
            PrintWindow(now);
    }

    /// <summary>Measure four <c>GamePad.GetState</c> calls (the count in the game's <c>GameRunner.Update</c>) to attribute the outer pre-update cost. Diagnostic only.</summary>
    public static void MeasureGamePads()
    {
        if (!Enabled)
            return;
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < 4; i++)
            _ = GamePad.GetState((PlayerIndex)i);
        Add(UpdateProfileSlot.GamePadsEstimate, Stopwatch.GetTimestamp() - start);
    }



    private static void PrintWindow(long now)
    {
        double ticksToUs = 1_000_000.0 / Stopwatch.Frequency;
        long Us(long ticks) => (long)(ticks * ticksToUs);

        int ticks = WindowTicks;
        long windowMs = (long)((now - WindowStart) * 1000.0 / Stopwatch.Frequency);
        int gc0 = GC.CollectionCount(0) - WindowGc0;
        int gc1 = GC.CollectionCount(1) - WindowGc1;
        int gc2 = GC.CollectionCount(2) - WindowGc2;

        long runnerPre = Totals[UpdateProfileSlot.RunnerOuterPre] - Totals[UpdateProfileSlot.OgPre];
        long runnerPost = Totals[UpdateProfileSlot.RunnerOuterPost] - Totals[UpdateProfileSlot.OgPost];
        long opiOther = Totals[UpdateProfileSlot.OpiTotal]
            - Totals[UpdateProfileSlot.OpiPre]
            - Totals[UpdateProfileSlot.OpiCommands]
            - Totals[UpdateProfileSlot.OpiInput]
            - Totals[UpdateProfileSlot.OpiSpecial]
            - Totals[UpdateProfileSlot.WatchUpdate]
            - Totals[UpdateProfileSlot.WatchSnapshot]
            - Totals[UpdateProfileSlot.WatchReset]
            - Totals[UpdateProfileSlot.PreSave]
            - Totals[UpdateProfileSlot.PreWindow]
            - Totals[UpdateProfileSlot.PreInput]
            - Totals[UpdateProfileSlot.PreMenu]
            - Totals[UpdateProfileSlot.PreWorld]
            - Totals[UpdateProfileSlot.PreGame]
            - Totals[UpdateProfileSlot.TickPre]
            - Totals[UpdateProfileSlot.ApplyOverrides]
            - Totals[UpdateProfileSlot.GameUpdate]
            - Totals[UpdateProfileSlot.TickPost]
            - Totals[UpdateProfileSlot.OpiTail];
        long eventOverhead = Totals[UpdateProfileSlot.EventRaise] - Totals[UpdateProfileSlot.EventHandlers] - Totals[UpdateProfileSlot.EventLoadingProgress];

        StringBuilder sb = Line;
        sb.Clear();
        sb.Append("smapi-profile: ticks=").Append(ticks)
            .Append(" window=").Append(windowMs).Append("ms")
            .Append(" total=").Append(Us(Totals[UpdateProfileSlot.OgTotal])).Append("us")
            .Append(" | og.pre=").Append(Us(Totals[UpdateProfileSlot.OgPre])).Append("us")
            .Append(" runner.pre=").Append(Us(runnerPre)).Append("us")
            .Append(" sgame=").Append(Us(Totals[UpdateProfileSlot.SGameTotal])).Append("us")
            .Append(" runner.post=").Append(Us(runnerPost)).Append("us")
            .Append(" og.post=").Append(Us(Totals[UpdateProfileSlot.OgPost])).Append("us")
            .Append(" | opi=").Append(Us(Totals[UpdateProfileSlot.OpiTotal])).Append("us")
            .Append(" (pre=").Append(Us(Totals[UpdateProfileSlot.OpiPre]))
            .Append(" cmd=").Append(Us(Totals[UpdateProfileSlot.OpiCommands]))
            .Append(" input=").Append(Us(Totals[UpdateProfileSlot.OpiInput]))
            .Append(" special=").Append(Us(Totals[UpdateProfileSlot.OpiSpecial]))
            .Append(" watch.upd=").Append(Us(Totals[UpdateProfileSlot.WatchUpdate]))
            .Append(" watch.snap=").Append(Us(Totals[UpdateProfileSlot.WatchSnapshot]))
            .Append(" watch.reset=").Append(Us(Totals[UpdateProfileSlot.WatchReset]))
            .Append(" pre.save=").Append(Us(Totals[UpdateProfileSlot.PreSave]))
            .Append(" pre.win=").Append(Us(Totals[UpdateProfileSlot.PreWindow]))
            .Append(" pre.in=").Append(Us(Totals[UpdateProfileSlot.PreInput]))
            .Append(" pre.menu=").Append(Us(Totals[UpdateProfileSlot.PreMenu]))
            .Append(" pre.world=").Append(Us(Totals[UpdateProfileSlot.PreWorld]))
            .Append(" pre.game=").Append(Us(Totals[UpdateProfileSlot.PreGame]))
            .Append(" tick.pre=").Append(Us(Totals[UpdateProfileSlot.TickPre]))
            .Append(" apply=").Append(Us(Totals[UpdateProfileSlot.ApplyOverrides]))
            .Append(" update=").Append(Us(Totals[UpdateProfileSlot.GameUpdate]))
            .Append(" tick.post=").Append(Us(Totals[UpdateProfileSlot.TickPost]))
            .Append(" tail=").Append(Us(Totals[UpdateProfileSlot.OpiTail]))
            .Append(" other=").Append(Us(opiOther)).Append("us)")
            .Append(" | ev.raise=").Append(Us(Totals[UpdateProfileSlot.EventRaise])).Append("us")
            .Append(" ev.handlers=").Append(Us(Totals[UpdateProfileSlot.EventHandlers])).Append("us")
            .Append(" ev.lp=").Append(Us(Totals[UpdateProfileSlot.EventLoadingProgress])).Append("us")
            .Append(" ev.overhead=").Append(Us(eventOverhead)).Append("us")
            .Append(" | pad4est=").Append(Us(Totals[UpdateProfileSlot.GamePadsEstimate])).Append("us")
            .Append(" | gc=").Append(gc0).Append('/').Append(gc1).Append('/').Append(gc2)
            .Append(" | max total=").Append(Us(Max[UpdateProfileSlot.OgTotal]))
            .Append(" opi=").Append(Us(Max[UpdateProfileSlot.OpiTotal]))
            .Append(" update=").Append(Us(Max[UpdateProfileSlot.GameUpdate]))
            .Append(" watch.upd=").Append(Us(Max[UpdateProfileSlot.WatchUpdate]))
            .Append(" watch.snap=").Append(Us(Max[UpdateProfileSlot.WatchSnapshot]))
            .Append(" input=").Append(Us(Max[UpdateProfileSlot.OpiInput]))
            .Append(" ev.raise=").Append(Us(Max[UpdateProfileSlot.EventRaise])).Append("us");
        TryWriteLine(sb.ToString());

        EventScratch.Clear();
        foreach (EventStat stat in Events.Values)
        {
            if (stat.Raises > 0)
                EventScratch.Add(stat);
        }
        EventScratch.Sort(static (a, b) => b.Ticks.CompareTo(a.Ticks));

        sb.Clear();
        sb.Append("smapi-profile-events:");
        int count = Math.Min(EventScratch.Count, 16);
        for (int i = 0; i < count; i++)
        {
            EventStat stat = EventScratch[i];
            sb.Append(' ').Append(stat.Name)
                .Append(" r=").Append(stat.Raises)
                .Append(" h=").Append(stat.Handlers)
                .Append(" us=").Append(Us(stat.Ticks))
                .Append(" hus=").Append(Us(stat.HandlerTicks))
                .Append(" lp=").Append(Us(stat.LoadingProgressTicks))
                .Append(" |");
        }
        if (count == 0)
            sb.Append(" none");
        TryWriteLine(sb.ToString());

        HandlerScratch.Clear();
        foreach (HandlerStat handlerStat in Handlers.Values)
        {
            if (handlerStat.Calls > 0)
                HandlerScratch.Add(handlerStat);
        }
        HandlerScratch.Sort(static (a, b) => b.Ticks.CompareTo(a.Ticks));

        sb.Clear();
        sb.Append("smapi-profile-handlers:");
        int handlerCountOut = Math.Min(HandlerScratch.Count, 12);
        for (int i = 0; i < handlerCountOut; i++)
        {
            HandlerStat handlerStat = HandlerScratch[i];
            sb.Append(' ').Append(handlerStat.Event)
                .Append('[').Append(handlerStat.Mod).Append("] c=").Append(handlerStat.Calls)
                .Append(" us=").Append(Us(handlerStat.Ticks))
                .Append(" |");
        }
        if (handlerCountOut == 0)
            sb.Append(" none");
        TryWriteLine(sb.ToString());

        Array.Clear(Totals, 0, Totals.Length);
        Array.Clear(Max, 0, Max.Length);
        foreach (EventStat stat in Events.Values)
            stat.Reset();
        foreach (HandlerStat handlerStat in Handlers.Values)
            handlerStat.Reset();
        WindowStart = now;
        WindowTicks = 0;
        WindowGc0 = GC.CollectionCount(0);
        WindowGc1 = GC.CollectionCount(1);
        WindowGc2 = GC.CollectionCount(2);
    }

    internal sealed class HandlerStat
    {
        public readonly string Event;
        public readonly string Mod;
        public int Calls;
        public long Ticks;

        public HandlerStat(string eventName, string mod)
        {
            this.Event = eventName;
            this.Mod = mod;
        }

        public void Reset()
        {
            this.Calls = 0;
            this.Ticks = 0;
        }
    }

    internal sealed class EventStat
    {
        public readonly string Name;
        public int Raises;
        public int Handlers;
        public long Ticks;
        public long HandlerTicks;
        public long LoadingProgressTicks;

        public EventStat(string name)
        {
            this.Name = name;
        }

        public void Reset()
        {
            this.Raises = 0;
            this.Handlers = 0;
            this.Ticks = 0;
            this.HandlerTicks = 0;
            this.LoadingProgressTicks = 0;
        }
    }
}
