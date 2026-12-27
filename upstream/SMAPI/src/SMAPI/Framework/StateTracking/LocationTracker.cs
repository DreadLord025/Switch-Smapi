using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewModdingAPI.Framework.StateTracking.FieldWatchers;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.Objects;
using StardewValley.TerrainFeatures;
using SObject = StardewValley.Object;

namespace StardewModdingAPI.Framework.StateTracking;

/// <summary>Tracks changes to a location's data.</summary>
internal class LocationTracker : IWatcher
{
    /*********
    ** Fields
    *********/
    /// <summary>The underlying watchers.</summary>
    private readonly List<IWatcher> Watchers = [];

    /// <summary>The callback passed to the watchers/chest trackers to mark this tracker dirty (null in legacy mode).</summary>
    private readonly Action? OnChanged;


    /*********
    ** Accessors
    *********/
    /// <inheritdoc />
    public string Name { get; }

    /// <inheritdoc />
    public bool IsChanged
    {
        get
        {
            for (int i = 0; i < this.Watchers.Count; i++)
            {
                if (this.Watchers[i].IsChanged)
                    return true;
            }
            return false;
        }
    }

    /// <summary>The tracked location.</summary>
    public GameLocation Location { get; }

    /// <summary>Tracks added or removed buildings.</summary>
    public ICollectionWatcher<Building> BuildingsWatcher { get; }

    /// <summary>Tracks added or removed debris.</summary>
    public ICollectionWatcher<Debris> DebrisWatcher { get; }

    /// <summary>Tracks added or removed large terrain features.</summary>
    public ICollectionWatcher<LargeTerrainFeature> LargeTerrainFeaturesWatcher { get; }

    /// <summary>Tracks added or removed NPCs.</summary>
    public ICollectionWatcher<NPC> NpcsWatcher { get; }

    /// <summary>Tracks added or removed objects.</summary>
    public IDictionaryWatcher<Vector2, SObject> ObjectsWatcher { get; }

    /// <summary>Tracks added or removed terrain features.</summary>
    public IDictionaryWatcher<Vector2, TerrainFeature> TerrainFeaturesWatcher { get; }

    /// <summary>Tracks added or removed furniture.</summary>
    public ICollectionWatcher<Furniture> FurnitureWatcher { get; }

    /// <summary>Tracks items added or removed to chests.</summary>
    public Dictionary<Vector2, ChestTracker> ChestWatchers { get; } = new();

    /// <summary>The owning world locations tracker (fast path; null until added or after removal).</summary>
    internal WorldLocationsTracker? Owner { get; set; }

    /// <summary>Whether this tracker has pending changes since its last reset (fast path).</summary>
    internal bool IsDirty { get; private set; }

    /// <summary>Whether this tracker was removed/disposed (fast path; skipped by the owner's dirty loops).</summary>
    internal bool IsDetached { get; private set; }


    /*********
    ** Public methods
    *********/
    /// <summary>Construct an instance.</summary>
    /// <param name="location">The location to track.</param>
    public LocationTracker(GameLocation location)
    {
        this.Name = $"Locations.{location.NameOrUniqueName}";
        this.Location = location;

        // dirty tracking callback (fast path only; null keeps the legacy behavior)
        Action? onChanged = UpdateTuning.FastUpdate ? this.MarkDirty : null;
        this.OnChanged = onChanged;

        // init watchers
        this.BuildingsWatcher = WatcherFactory.ForNetCollection($"{this.Name}.{nameof(location.buildings)}", location.buildings, onChanged);
        this.DebrisWatcher = WatcherFactory.ForNetCollection($"{this.Name}.{nameof(location.debris)}", location.debris, onChanged);
        this.LargeTerrainFeaturesWatcher = WatcherFactory.ForNetCollection($"{this.Name}.{nameof(location.largeTerrainFeatures)}", location.largeTerrainFeatures, onChanged);
        this.NpcsWatcher = WatcherFactory.ForNetCollection($"{this.Name}.{nameof(location.characters)}", location.characters, onChanged);
        this.ObjectsWatcher = WatcherFactory.ForNetDictionary($"{this.Name}.{nameof(location.netObjects)}", location.netObjects, onChanged);
        this.TerrainFeaturesWatcher = WatcherFactory.ForNetDictionary($"{this.Name}.{nameof(location.terrainFeatures)}", location.terrainFeatures, onChanged);
        this.FurnitureWatcher = WatcherFactory.ForNetCollection($"{this.Name}.{nameof(location.furniture)}", location.furniture, onChanged);

        this.Watchers.AddRange([
            this.BuildingsWatcher,
            this.DebrisWatcher,
            this.LargeTerrainFeaturesWatcher,
            this.NpcsWatcher,
            this.ObjectsWatcher,
            this.TerrainFeaturesWatcher,
            this.FurnitureWatcher
        ]);

        this.UpdateChestWatcherList(added: location.Objects.Pairs, removed: Array.Empty<KeyValuePair<Vector2, SObject>>());
    }

    /// <summary>Mark this tracker as having pending changes (fast path; called by watcher/chest callbacks).</summary>
    internal void MarkDirty()
    {
        if (this.IsDirty || this.IsDetached)
            return;
        this.IsDirty = true;
        this.Owner?.AddDirtyTracker(this);
    }

    /// <inheritdoc />
    public void Update()
    {
        if (!UpdateTuning.FastUpdate)
        {
            foreach (IWatcher watcher in this.Watchers)
                watcher.Update();
        }

        // the collection/dictionary watchers are event-driven (their Update only checks disposal),
        // so only the chest watcher list and the chest inventory watchers need per-tick work
        if (this.ObjectsWatcher.IsChanged)
            this.UpdateChestWatcherList(added: this.ObjectsWatcher.Added, removed: this.ObjectsWatcher.Removed);

        foreach (ChestTracker watcher in this.ChestWatchers.Values)
            watcher.Update();
    }

    /// <inheritdoc />
    public void Reset()
    {
        foreach (IWatcher watcher in this.Watchers)
            watcher.Reset();

        foreach (ChestTracker watcher in this.ChestWatchers.Values)
            watcher.Reset();

        this.IsDirty = false;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        this.IsDetached = true;
        this.Owner = null;

        foreach (IWatcher watcher in this.Watchers)
            watcher.Dispose();

        foreach (ChestTracker watcher in this.ChestWatchers.Values)
            watcher.Dispose();
    }


    /*********
    ** Private methods
    *********/
    /// <summary>Update the watcher list for added or removed chests.</summary>
    /// <param name="added">The objects added to the location.</param>
    /// <param name="removed">The objects removed from the location.</param>
    private void UpdateChestWatcherList(IEnumerable<KeyValuePair<Vector2, SObject>> added, IEnumerable<KeyValuePair<Vector2, SObject>> removed)
    {
        // remove unused watchers
        foreach ((Vector2 tile, SObject? obj) in removed)
        {
            if (obj is Chest && this.ChestWatchers.TryGetValue(tile, out ChestTracker? watcher))
            {
                watcher.Dispose();
                this.ChestWatchers.Remove(tile);
            }
        }

        // add new watchers
        foreach ((Vector2 tile, SObject? obj) in added)
        {
            if (obj is Chest chest && !this.ChestWatchers.ContainsKey(tile))
                this.ChestWatchers.Add(tile, new ChestTracker($"{this.Name}.chest({tile})", chest, this.OnChanged));
        }
    }
}
