using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewModdingAPI.Framework.StateTracking;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.Objects;
using StardewValley.TerrainFeatures;

namespace StardewModdingAPI.Framework.StateTracking.Snapshots;

/// <summary>A frozen snapshot of a tracked location.</summary>
internal class LocationSnapshot
{
    /*********
    ** Accessors
    *********/
    /// <summary>The tracked location.</summary>
    public GameLocation Location { get; }

    /// <summary>The creation order of this snapshot (used to keep the changed-location event order stable).</summary>
    internal int Order { get; }

    /// <summary>The update stamp of the tick in which this snapshot was last refreshed (fast path).</summary>
    internal int Stamp;

    /// <summary>Whether this snapshot is currently in the changed-locations list (fast path).</summary>
    internal bool IsActive;

    /// <summary>Whether this snapshot has any change in the current tick (fast path).</summary>
    internal bool HasChanges;

    /// <summary>Tracks added or removed buildings.</summary>
    public SnapshotListDiff<Building> Buildings { get; } = new();

    /// <summary>Tracks added or removed debris.</summary>
    public SnapshotListDiff<Debris> Debris { get; } = new();

    /// <summary>Tracks added or removed large terrain features.</summary>
    public SnapshotListDiff<LargeTerrainFeature> LargeTerrainFeatures { get; } = new();

    /// <summary>Tracks added or removed NPCs.</summary>
    public SnapshotListDiff<NPC> Npcs { get; } = new();

    /// <summary>Tracks added or removed objects.</summary>
    public SnapshotListDiff<KeyValuePair<Vector2, Object>> Objects { get; } = new();

    /// <summary>Tracks added or removed terrain features.</summary>
    public SnapshotListDiff<KeyValuePair<Vector2, TerrainFeature>> TerrainFeatures { get; } = new();

    /// <summary>Tracks added or removed furniture.</summary>
    public SnapshotListDiff<Furniture> Furniture { get; } = new();

    /// <summary>Tracks changed chest inventories.</summary>
    public Dictionary<Chest, SnapshotItemListDiff> ChestItems { get; } = new();


    /*********
    ** Public methods
    *********/
    /// <summary>Construct an instance.</summary>
    /// <param name="location">The location to track.</param>
    /// <param name="order">The creation order of the snapshot.</param>
    public LocationSnapshot(GameLocation location, int order = 0)
    {
        this.Location = location;
        this.Order = order;
    }

    /// <summary>Update the tracked values.</summary>
    /// <param name="watcher">The watcher to snapshot.</param>
    public void Update(LocationTracker watcher)
    {
        // main lists
        this.Buildings.Update(watcher.BuildingsWatcher);
        this.Debris.Update(watcher.DebrisWatcher);
        this.LargeTerrainFeatures.Update(watcher.LargeTerrainFeaturesWatcher);
        this.Npcs.Update(watcher.NpcsWatcher);
        this.Objects.Update(watcher.ObjectsWatcher);
        this.TerrainFeatures.Update(watcher.TerrainFeaturesWatcher);
        this.Furniture.Update(watcher.FurnitureWatcher);

        bool hasChanges =
            this.Buildings.IsChanged
            || this.Debris.IsChanged
            || this.LargeTerrainFeatures.IsChanged
            || this.Npcs.IsChanged
            || this.Objects.IsChanged
            || this.TerrainFeatures.IsChanged
            || this.Furniture.IsChanged;

        // chest inventories
        this.ChestItems.Clear();
        foreach (ChestTracker tracker in watcher.ChestWatchers.Values)
        {
            if (tracker.HasPending && tracker.TryGetInventoryChanges(out SnapshotItemListDiff? changes))
            {
                this.ChestItems[tracker.Chest] = changes;
                hasChanges = true;
            }
        }

        this.HasChanges = hasChanges;
    }

    /// <summary>Clear all diff flags and copied values without consulting the watchers (used when a location was not updated this tick, fast path).</summary>
    internal void Clear()
    {
        this.Buildings.Clear();
        this.Debris.Clear();
        this.LargeTerrainFeatures.Clear();
        this.Npcs.Clear();
        this.Objects.Clear();
        this.TerrainFeatures.Clear();
        this.Furniture.Clear();
        if (this.ChestItems.Count != 0)
            this.ChestItems.Clear();
        this.HasChanges = false;
    }
}
