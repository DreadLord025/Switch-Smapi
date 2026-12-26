using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using StardewModdingAPI.Enums;
using StardewModdingAPI.Events;
using StardewModdingAPI.Framework.StateTracking.Comparers;
using StardewModdingAPI.Framework.StateTracking.FieldWatchers;
using StardewValley;

namespace StardewModdingAPI.Framework.StateTracking;

/// <summary>Tracks changes to a player's data.</summary>
internal class PlayerTracker : IDisposable
{
    /*********
    ** Fields
    *********/
    /// <summary>The player's inventory as of the last reset.</summary>
    private Dictionary<Item, int> PreviousInventory;

    /// <summary>The player's inventory change as of the last update.</summary>
    private Dictionary<Item, int> CurrentInventory;

    /// <summary>Whether <see cref="CurrentInventory"/> was collected since the last reset (fast path).</summary>
    private bool CurrentInventoryIsFresh;

    /// <summary>The player's last valid location.</summary>
    private GameLocation? LastValidLocation;

    /// <summary>The underlying watchers.</summary>
    private readonly List<IWatcher> Watchers = [];


    /*********
    ** Accessors
    *********/
    /// <summary>The player being tracked.</summary>
    public Farmer Player { get; }

    /// <summary>The player's current location.</summary>
    public IValueWatcher<GameLocation?> LocationWatcher { get; }

    /// <summary>Tracks changes to the player's skill levels.</summary>
    public IDictionary<SkillType, IValueWatcher<int>> SkillWatchers { get; }


    /*********
    ** Public methods
    *********/
    /// <summary>Construct an instance.</summary>
    /// <param name="player">The player to track.</param>
    public PlayerTracker(Farmer player)
    {
        // init player data
        this.Player = player;
        this.CurrentInventory = new Dictionary<Item, int>();
        this.PreviousInventory = new Dictionary<Item, int>();
        this.CollectInventory(this.CurrentInventory);
        foreach (KeyValuePair<Item, int> pair in this.CurrentInventory)
            this.PreviousInventory[pair.Key] = pair.Value;
        this.CurrentInventoryIsFresh = true;

        // init trackers
        this.LocationWatcher = WatcherFactory.ForReference($"player.{nameof(player.currentLocation)}", this.GetCurrentLocation);
        this.SkillWatchers = new Dictionary<SkillType, IValueWatcher<int>>
        {
            [SkillType.Combat] = WatcherFactory.ForNetValue($"player.{nameof(player.combatLevel)}", player.combatLevel),
            [SkillType.Farming] = WatcherFactory.ForNetValue($"player.{nameof(player.farmingLevel)}", player.farmingLevel),
            [SkillType.Fishing] = WatcherFactory.ForNetValue($"player.{nameof(player.fishingLevel)}", player.fishingLevel),
            [SkillType.Foraging] = WatcherFactory.ForNetValue($"player.{nameof(player.foragingLevel)}", player.foragingLevel),
            [SkillType.Luck] = WatcherFactory.ForNetValue($"player.{nameof(player.luckLevel)}", player.luckLevel),
            [SkillType.Mining] = WatcherFactory.ForNetValue($"player.{nameof(player.miningLevel)}", player.miningLevel)
        };

        // track watchers for convenience
        this.Watchers.Add(this.LocationWatcher);
        this.Watchers.AddRange(this.SkillWatchers.Values);
    }

    /// <summary>Update the current values if needed.</summary>
    public void Update()
    {
        // update valid location
        this.LastValidLocation = this.GetCurrentLocation();

        // update watchers
        foreach (IWatcher watcher in this.Watchers)
            watcher.Update();

        // update inventory
        if (UpdateTuning.FastUpdate)
        {
            this.CollectInventory(this.CurrentInventory);
            this.CurrentInventoryIsFresh = true;
        }
        else
            this.CurrentInventory = this.GetInventory();
    }

    /// <summary>Reset all trackers so their current values are the baseline.</summary>
    public void Reset()
    {
        foreach (IWatcher watcher in this.Watchers)
            watcher.Reset();

        if (UpdateTuning.FastUpdate)
        {
            // swap buffers: the collected inventory becomes the baseline, the old baseline is refilled next tick
            Dictionary<Item, int> oldPrevious = this.PreviousInventory;
            this.PreviousInventory = this.CurrentInventory;
            this.CurrentInventory = oldPrevious;
            this.CurrentInventoryIsFresh = false;
        }
        else
            this.PreviousInventory = this.CurrentInventory;
    }

    /// <summary>Get the player's current location, ignoring temporary null values.</summary>
    /// <remarks>The game will set <see cref="Character.currentLocation"/> to null in some cases, e.g. when they're a secondary player in multiplayer and transition to a location that hasn't been synced yet. While that's happening, this returns the player's last valid location instead.</remarks>
    public GameLocation? GetCurrentLocation()
    {
        return this.Player.currentLocation ?? this.LastValidLocation;
    }

    /// <summary>Get the inventory changes since the last update, if anything changed.</summary>
    /// <param name="changes">The inventory changes, or <c>null</c> if nothing changed.</param>
    /// <returns>Returns whether anything changed.</returns>
    public bool TryGetInventoryChanges([NotNullWhen(true)] out SnapshotItemListDiff? changes)
    {
        if (!UpdateTuning.FastUpdate)
        {
            IDictionary<Item, int> current = this.GetInventory();

            ISet<Item> added = new HashSet<Item>(new ObjectReferenceComparer<Item>());
            ISet<Item> removed = new HashSet<Item>(new ObjectReferenceComparer<Item>());
            foreach (Item item in this.PreviousInventory.Keys.Union(current.Keys))
            {
                if (!this.PreviousInventory.ContainsKey(item))
                    added.Add(item);
                else if (!current.ContainsKey(item))
                    removed.Add(item);
            }

            return SnapshotItemListDiff.TryGetChanges(added: added, removed: removed, stackSizes: this.PreviousInventory, out changes);
        }

        // fast path: compare the previous baseline with the inventory collected in Update() (no sets/arrays when unchanged)
        if (!this.CurrentInventoryIsFresh)
        {
            this.CollectInventory(this.CurrentInventory);
            this.CurrentInventoryIsFresh = true;
        }

        List<Item>? addedItems = null;
        foreach (Item item in this.CurrentInventory.Keys)
        {
            if (!this.PreviousInventory.ContainsKey(item))
                (addedItems ??= []).Add(item);
        }

        List<Item>? removedItems = null;
        List<ItemStackSizeChange>? quantityChanged = null;
        foreach (KeyValuePair<Item, int> pair in this.PreviousInventory)
        {
            Item item = pair.Key;
            if (!this.CurrentInventory.ContainsKey(item))
                (removedItems ??= []).Add(item);
            if (item.Stack != pair.Value)
                (quantityChanged ??= []).Add(new ItemStackSizeChange(item, pair.Value, item.Stack));
        }

        if (addedItems == null && removedItems == null && quantityChanged == null)
        {
            changes = null;
            return false;
        }

        changes = new SnapshotItemListDiff(
            added: addedItems?.ToArray() ?? [],
            removed: removedItems?.ToArray() ?? [],
            sizesChanged: quantityChanged?.ToArray() ?? []
        );
        return true;
    }

    /// <summary>Release watchers and resources.</summary>
    public void Dispose()
    {
        this.PreviousInventory.Clear();
        this.CurrentInventory.Clear();

        foreach (IWatcher watcher in this.Watchers)
            watcher.Dispose();
    }


    /*********
    ** Private methods
    *********/
    /// <summary>Get the player's current inventory.</summary>
    private Dictionary<Item, int> GetInventory()
    {
        return this.Player.Items
            .Where(n => n != null)
            .Distinct()
            .ToDictionary(n => n, n => n.Stack);
    }

    /// <summary>Collect the player's current inventory into the target dictionary without LINQ allocations.</summary>
    /// <param name="target">The dictionary to clear and fill.</param>
    private void CollectInventory(Dictionary<Item, int> target)
    {
        target.Clear();
        foreach (Item item in this.Player.Items)
        {
            if (item != null && !target.ContainsKey(item))
                target[item] = item.Stack;
        }
    }
}
