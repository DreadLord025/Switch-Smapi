using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Netcode;
using StardewModdingAPI.Enums;
using StardewModdingAPI.Events;
using StardewModdingAPI.Framework.StateTracking.Comparers;
using StardewModdingAPI.Framework.StateTracking.FieldWatchers;
using StardewValley;
using StardewValley.Inventories;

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

    /// <summary>Whether an inventory slot/stack/replacement event fired since the last reset (fast path).</summary>
    private bool InventoryHasChanges;

    /// <summary>The inventory instance the event handlers are subscribed to (fast path).</summary>
    private Inventory? TrackedInventory;

    /// <summary>Items whose stack field change events are currently subscribed (fast path).</summary>
    private readonly HashSet<Item> SubscribedItems = new(new ObjectReferenceComparer<Item>());

    /// <summary>The cached delegate subscribed to tracked items' stack field change events.</summary>
    private readonly FieldChange<NetInt, int> StackChangedHandler;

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
        this.StackChangedHandler = this.OnItemStackChanged;
        this.CurrentInventory = new Dictionary<Item, int>();
        this.PreviousInventory = new Dictionary<Item, int>();
        this.CollectInventory(this.CurrentInventory, player.Items);
        foreach (KeyValuePair<Item, int> pair in this.CurrentInventory)
            this.PreviousInventory[pair.Key] = pair.Value;
        this.CurrentInventoryIsFresh = true;
        if (UpdateTuning.FastUpdate)
            this.BindInventory(player.Items);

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
        if (!UpdateTuning.FastUpdate)
        {
            // update valid location
            this.LastValidLocation = this.GetCurrentLocation();

            // update watchers
            foreach (IWatcher watcher in this.Watchers)
                watcher.Update();

            // update inventory
            this.CurrentInventory = this.GetInventory();
            return;
        }

        // update valid location and the polled location watcher (the skill watchers are event-driven)
        this.LastValidLocation = this.GetCurrentLocation();
        this.LocationWatcher.Update();

        // rebind if the game replaced the player's inventory object
        Inventory items = this.Player.Items;
        if (!ReferenceEquals(items, this.TrackedInventory))
        {
            this.UnbindInventory();
            this.BindInventory(items);
            this.InventoryHasChanges = true;
            this.CurrentInventoryIsFresh = false;
        }

        // re-collect only when an inventory event fired since the last reset
        if (this.InventoryHasChanges)
        {
            this.CollectInventory(this.CurrentInventory, items);
            this.CurrentInventoryIsFresh = true;
        }
    }

    /// <summary>Reset all trackers so their current values are the baseline.</summary>
    public void Reset()
    {
        if (!UpdateTuning.FastUpdate)
        {
            foreach (IWatcher watcher in this.Watchers)
                watcher.Reset();

            this.PreviousInventory = this.CurrentInventory;
            return;
        }

        foreach (IWatcher watcher in this.Watchers)
            watcher.Reset();

        if (this.InventoryHasChanges)
        {
            // swap buffers: the collected inventory becomes the baseline, the old baseline is refilled next tick
            Dictionary<Item, int> oldPrevious = this.PreviousInventory;
            this.PreviousInventory = this.CurrentInventory;
            this.CurrentInventory = oldPrevious;
            this.CurrentInventoryIsFresh = false;
            this.InventoryHasChanges = false;
            this.SyncSubscriptions();
        }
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

        // fast path: nothing changed since the last reset if no slot/replace/stack event fired
        if (!this.InventoryHasChanges)
        {
            changes = null;
            return false;
        }
        if (!this.CurrentInventoryIsFresh)
        {
            this.CollectInventory(this.CurrentInventory, this.Player.Items);
            this.CurrentInventoryIsFresh = true;
        }

        // compare the previous baseline with the inventory collected in Update() (no sets/arrays when unchanged)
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
        if (UpdateTuning.FastUpdate)
            this.UnbindInventory();

        this.PreviousInventory.Clear();
        this.CurrentInventory.Clear();

        foreach (IWatcher watcher in this.Watchers)
            watcher.Dispose();
    }


    /*********
    ** Private methods
    *********/
    /// <summary>Handle an inventory slot change (fast path: only flags that the inventory must be re-collected).</summary>
    private void OnInventorySlotChanged(Inventory inventory, int index, Item? oldValue, Item? newValue)
    {
        this.InventoryHasChanges = true;
    }

    /// <summary>Handle an inventory replacement (fast path: only flags that the inventory must be re-collected).</summary>
    private void OnInventoryReplaced(Inventory inventory, IList<Item> oldValues, IList<Item> newValues)
    {
        this.InventoryHasChanges = true;
    }

    /// <summary>Handle a stack size change on a tracked item (fast path).</summary>
    private void OnItemStackChanged(NetInt field, int oldValue, int newValue)
    {
        if (oldValue != newValue)
            this.InventoryHasChanges = true;
    }

    /// <summary>Subscribe to the inventory's change events and its current items' stack changes (fast path).</summary>
    /// <param name="items">The inventory to watch.</param>
    private void BindInventory(Inventory items)
    {
        this.TrackedInventory = items;
        items.OnSlotChanged += this.OnInventorySlotChanged;
        items.OnInventoryReplaced += this.OnInventoryReplaced;
        this.SubscribedItems.Clear();
        int count = items.Count;
        for (int i = 0; i < count; i++)
        {
            Item? item = items[i];
            if (item != null && this.SubscribedItems.Add(item))
                item.stack.fieldChangeVisibleEvent += this.StackChangedHandler;
        }
    }

    /// <summary>Unsubscribe from the tracked inventory's events and all item stack changes (fast path).</summary>
    private void UnbindInventory()
    {
        if (this.TrackedInventory is { } inventory)
        {
            inventory.OnSlotChanged -= this.OnInventorySlotChanged;
            inventory.OnInventoryReplaced -= this.OnInventoryReplaced;
            this.TrackedInventory = null;
        }
        if (this.SubscribedItems.Count != 0)
        {
            foreach (Item item in this.SubscribedItems)
                item.stack.fieldChangeVisibleEvent -= this.StackChangedHandler;
            this.SubscribedItems.Clear();
        }
    }

    /// <summary>Align the item stack subscriptions with the new baseline inventory (fast path, called after reset when the inventory changed).</summary>
    private void SyncSubscriptions()
    {
        if (this.SubscribedItems.Count != 0)
        {
            List<Item>? stale = null;
            foreach (Item item in this.SubscribedItems)
            {
                if (!this.PreviousInventory.ContainsKey(item))
                    (stale ??= []).Add(item);
            }
            if (stale != null)
            {
                foreach (Item item in stale)
                {
                    item.stack.fieldChangeVisibleEvent -= this.StackChangedHandler;
                    this.SubscribedItems.Remove(item);
                }
            }
        }

        foreach (Item item in this.PreviousInventory.Keys)
        {
            if (this.SubscribedItems.Add(item))
                item.stack.fieldChangeVisibleEvent += this.StackChangedHandler;
        }
    }

    /// <summary>Get the player's current inventory.</summary>
    private Dictionary<Item, int> GetInventory()
    {
        return this.Player.Items
            .Where(n => n != null)
            .Distinct()
            .ToDictionary(n => n, n => n.Stack);
    }

    /// <summary>Collect the player's current inventory into the target dictionary without LINQ/enumerator allocations.</summary>
    /// <param name="target">The dictionary to clear and fill.</param>
    /// <param name="items">The inventory to read.</param>
    private void CollectInventory(Dictionary<Item, int> target, Inventory items)
    {
        target.Clear();
        int count = items.Count;
        for (int i = 0; i < count; i++)
        {
            Item? item = items[i];
            if (item != null)
                target.TryAdd(item, item.Stack);
        }
    }
}
