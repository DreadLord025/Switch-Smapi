using System.Collections.Generic;
using StardewModdingAPI.Framework.StateTracking.Comparers;
using StardewValley;

namespace StardewModdingAPI.Framework.StateTracking.Snapshots;

/// <summary>A frozen snapshot of the tracked game locations.</summary>
internal class WorldLocationsSnapshot
{
    /*********
    ** Fields
    *********/
    /// <summary>A map of tracked locations.</summary>
    private readonly Dictionary<GameLocation, LocationSnapshot> LocationsDict = new(new ObjectReferenceComparer<GameLocation>());

    /// <summary>The pooled list instance for <see cref="GetMissingLocations"/>.</summary>
    private static readonly List<GameLocation> PooledMissingLocations = [];

    /// <summary>The location snapshots that changed in the last update (fast path; cleared in the next update when unchanged).</summary>
    private readonly List<LocationSnapshot> ActiveSnapshots = [];

    /// <summary>The tracker's <see cref="WorldLocationsTracker.LocationsVersion"/> at the last update (fast path).</summary>
    private int LastLocationsVersion = -1;

    /// <summary>The current update stamp (fast path).</summary>
    private int UpdateStamp;

    /// <summary>The next snapshot creation order (fast path).</summary>
    private int NextOrder;


    /*********
    ** Accessors
    *********/
    /// <summary>Tracks changes to the location list.</summary>
    public SnapshotListDiff<GameLocation> LocationList { get; } = new();

    /// <summary>The tracked locations.</summary>
    public IEnumerable<LocationSnapshot> Locations => this.LocationsDict.Values;

    /// <summary>The location snapshots with changes in the current tick, in a stable creation order (fast path).</summary>
    internal List<LocationSnapshot> ChangedLocations => this.ActiveSnapshots;


    /*********
    ** Public methods
    *********/
    /// <summary>Update the tracked values.</summary>
    /// <param name="watcher">The watcher to snapshot.</param>
    public void Update(WorldLocationsTracker watcher)
    {
        if (UpdateTuning.FastUpdate)
        {
            this.UpdateFast(watcher);
            return;
        }

        // legacy path: refresh every tracked location each tick
        // update location list
        this.LocationList.Update(watcher.IsLocationListChanged, watcher.Added, watcher.Removed);

        // remove missing locations
        foreach (var key in this.GetMissingLocations(watcher))
            this.LocationsDict.Remove(key);

        // update locations
        foreach (LocationTracker locationWatcher in watcher.LocationTrackers)
        {
            if (!this.LocationsDict.TryGetValue(locationWatcher.Location, out LocationSnapshot? snapshot))
                this.LocationsDict[locationWatcher.Location] = snapshot = new LocationSnapshot(locationWatcher.Location);

            snapshot.Update(locationWatcher);
        }
    }


    /*********
    ** Private methods
    *********/
    /// <summary>Update only the dirty locations and clear previously changed snapshots that are unchanged this tick (fast path).</summary>
    /// <param name="watcher">The watcher to snapshot.</param>
    private void UpdateFast(WorldLocationsTracker watcher)
    {
        this.UpdateStamp++;
        this.LocationList.Update(watcher.IsLocationListChanged, watcher.Added, watcher.Removed);

        // remove missing locations only when the tracked location dictionary changed (rare) instead of scanning all locations every tick
        if (this.LastLocationsVersion != watcher.LocationsVersion)
        {
            this.LastLocationsVersion = watcher.LocationsVersion;
            List<GameLocation> missing = this.GetMissingLocations(watcher);
            for (int i = 0; i < missing.Count; i++)
                this.LocationsDict.Remove(missing[i]);
        }

        // update only the locations with pending changes
        List<LocationTracker> dirty = watcher.DirtyTrackers;
        for (int i = 0; i < dirty.Count; i++)
        {
            LocationTracker locationWatcher = dirty[i];
            if (locationWatcher.IsDetached)
                continue;
            if (!this.LocationsDict.TryGetValue(locationWatcher.Location, out LocationSnapshot? snapshot))
                this.LocationsDict[locationWatcher.Location] = snapshot = new LocationSnapshot(locationWatcher.Location, this.NextOrder++);

            snapshot.Update(locationWatcher);
            snapshot.Stamp = this.UpdateStamp;
            if (snapshot.HasChanges && !snapshot.IsActive)
            {
                snapshot.IsActive = true;
                this.ActiveSnapshots.Add(snapshot);
            }
        }

        // clear snapshots that changed last tick but were not refreshed this tick (or were refreshed and are clean now)
        List<LocationSnapshot> active = this.ActiveSnapshots;
        for (int i = active.Count - 1; i >= 0; i--)
        {
            LocationSnapshot snapshot = active[i];
            if (snapshot.Stamp != this.UpdateStamp)
                snapshot.Clear();
            if (snapshot.Stamp != this.UpdateStamp || !snapshot.HasChanges)
            {
                snapshot.IsActive = false;
                active.RemoveAt(i);
            }
        }

        // keep a stable creation order for per-location events when several locations changed in the same tick
        if (active.Count > 1)
            active.Sort(static (a, b) => a.Order.CompareTo(b.Order));
    }

    /// <summary>Get the watched locations which no longer exist in the world, if any.</summary>
    /// <param name="watcher">The location list tracker.</param>
    private List<GameLocation> GetMissingLocations(WorldLocationsTracker watcher)
    {
        List<GameLocation> list = WorldLocationsSnapshot.PooledMissingLocations;
        if (list.Count > 0)
            list.Clear();

        foreach (GameLocation location in this.LocationsDict.Keys)
        {
            if (!watcher.HasLocationTracker(location))
                list.Add(location);
        }

        return list;
    }
}
