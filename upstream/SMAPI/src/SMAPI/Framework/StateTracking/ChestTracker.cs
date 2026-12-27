using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Netcode;
using StardewModdingAPI.Events;
using StardewModdingAPI.Framework.StateTracking.Comparers;
using StardewModdingAPI.Framework.StateTracking.FieldWatchers;
using StardewValley;
using StardewValley.Inventories;
using StardewValley.Objects;

namespace StardewModdingAPI.Framework.StateTracking;

/// <summary>Tracks changes to a chest's items.</summary>
internal class ChestTracker : IDisposable
{
    /*********
    ** Fields
    *********/
    /// <summary>The item stack sizes as of the last update.</summary>
    private readonly Dictionary<Item, int> StackSizes;

    /// <summary>Items added since the last update.</summary>
    private readonly HashSet<Item> Added = new(new ObjectReferenceComparer<Item>());

    /// <summary>Items removed since the last update.</summary>
    private readonly HashSet<Item> Removed = new(new ObjectReferenceComparer<Item>());

    /// <summary>Items whose stack size changed since the last reset (fast path; filled by stack field change events).</summary>
    private readonly HashSet<Item> StackDirty = new(new ObjectReferenceComparer<Item>());

    /// <summary>The underlying inventory watcher.</summary>
    private readonly InventoryWatcher InventoryWatcher;

    /// <summary>An optional callback invoked when a change is detected (used for dirty tracking).</summary>
    private readonly Action? OnChanged;

    /// <summary>Maps a tracked item's stack field to the item (fast path; used to attribute stack field change events).</summary>
    private readonly Dictionary<NetInt, Item> ItemsByStackField = new(new ObjectReferenceComparer<NetInt>());

    /// <summary>The cached delegate subscribed to <see cref="Item.stack"/> change events.</summary>
    private readonly FieldChange<NetInt, int> StackChangedHandler;


    /*********
    ** Accessors
    *********/
    /// <summary>The chest being tracked.</summary>
    public Chest Chest { get; }

    /// <summary>Whether any change is pending since the last reset (fast path; always true in legacy mode).</summary>
    internal bool HasPending { get; private set; }


    /*********
    ** Public methods
    *********/
    /// <summary>Construct an instance.</summary>
    /// <param name="name">A name which identifies what the watcher is watching, used for troubleshooting.</param>
    /// <param name="chest">The chest being tracked.</param>
    /// <param name="onChanged">An optional callback invoked when a change is detected.</param>
    public ChestTracker(string name, Chest chest, Action? onChanged = null)
    {
        this.Chest = chest;
        this.OnChanged = onChanged;
        this.StackChangedHandler = this.OnItemStackChanged;
        this.InventoryWatcher = new InventoryWatcher($"{name}.{nameof(chest.Items)}", chest.Items, this.OnInventoryChanged);

        if (UpdateTuning.FastUpdate)
        {
            this.StackSizes = new Dictionary<Item, int>();
            Inventory items = chest.Items;
            int count = items.Count;
            for (int i = 0; i < count; i++)
            {
                Item? item = items[i];
                if (item != null && !this.StackSizes.ContainsKey(item))
                {
                    this.StackSizes[item] = item.Stack;
                    this.Subscribe(item);
                }
            }
        }
        else
        {
            this.StackSizes = chest.Items
                .Where(n => n != null)
                .Distinct()
                .ToDictionary(n => n, n => n.Stack);
            this.HasPending = true;
        }
    }

    /// <summary>Update the current values if needed.</summary>
    public void Update()
    {
        // update watcher
        if (!UpdateTuning.FastUpdate)
        {
            this.InventoryWatcher.Update();
            if (!this.InventoryWatcher.IsChanged)
                return;

            foreach (Item item in this.InventoryWatcher.Added)
                this.Added.Add(item);
            foreach (Item item in this.InventoryWatcher.Removed)
            {
                if (!this.Added.Remove(item)) // item didn't change if it was both added and removed, so remove it from both lists
                    this.Removed.Add(item);
            }
            foreach (Item item in this.Removed)
                this.StackSizes.Remove(item);
            return;
        }

        if (!this.InventoryWatcher.IsChanged)
            return; // only stack sizes changed (already tracked via StackDirty) or nothing changed

        foreach (Item item in this.InventoryWatcher.Added)
            this.Added.Add(item);
        foreach (Item item in this.InventoryWatcher.Removed)
        {
            if (!this.Added.Remove(item)) // item didn't change if it was both added and removed, so remove it from both lists
                this.Removed.Add(item);
        }

        // stop tracking removed stacks
        foreach (Item item in this.Removed)
        {
            if (this.StackSizes.Remove(item))
                this.Unsubscribe(item);
            this.StackDirty.Remove(item);
        }
    }

    /// <summary>Reset all trackers so their current values are the baseline.</summary>
    public void Reset()
    {
        if (!UpdateTuning.FastUpdate)
        {
            // update stack sizes
            foreach (Item item in this.StackSizes.Keys)
                this.StackSizes[item] = item.Stack;
            foreach (Item item in this.Added)
                this.StackSizes[item] = item.Stack;

            // update watcher
            this.InventoryWatcher.Reset();
            this.Added.Clear();
            this.Removed.Clear();
            return;
        }

        if (!this.HasPending)
            return; // nothing changed since the last reset

        // update only stacks that changed (tracked via stack change events) and new items
        foreach (Item item in this.StackDirty)
        {
            if (this.StackSizes.ContainsKey(item))
                this.StackSizes[item] = item.Stack;
        }
        foreach (Item item in this.Added)
        {
            if (this.StackSizes.ContainsKey(item))
                this.StackSizes[item] = item.Stack;
            else
            {
                this.StackSizes[item] = item.Stack;
                this.Subscribe(item);
            }
        }

        this.InventoryWatcher.Reset();
        this.Added.Clear();
        this.Removed.Clear();
        this.StackDirty.Clear();
        this.HasPending = false;
    }

    /// <summary>Get the inventory changes since the last update, if anything changed.</summary>
    /// <param name="changes">The inventory changes, or <c>null</c> if nothing changed.</param>
    /// <returns>Returns whether anything changed.</returns>
    public bool TryGetInventoryChanges([NotNullWhen(true)] out SnapshotItemListDiff? changes)
    {
        if (!UpdateTuning.FastUpdate)
            return SnapshotItemListDiff.TryGetChanges(added: this.Added, removed: this.Removed, stackSizes: this.StackSizes, out changes);

        if (!this.HasPending)
        {
            changes = null;
            return false;
        }

        // fast path: only the stacks flagged by stack change events can have a changed quantity
        int changedCount = 0;
        foreach (Item item in this.StackDirty)
        {
            if (this.StackSizes.TryGetValue(item, out int stack) && item.Stack != stack)
                changedCount++;
        }
        if (changedCount == 0 && this.Added.Count == 0 && this.Removed.Count == 0)
        {
            changes = null;
            return false;
        }

        Item[] addedItems = this.Added.Count == 0 ? [] : new Item[this.Added.Count];
        if (addedItems.Length > 0)
            this.Added.CopyTo(addedItems, 0);
        Item[] removedItems = this.Removed.Count == 0 ? [] : new Item[this.Removed.Count];
        if (removedItems.Length > 0)
            this.Removed.CopyTo(removedItems, 0);

        ItemStackSizeChange[] sizesChanged = changedCount == 0 ? [] : new ItemStackSizeChange[changedCount];
        if (changedCount > 0)
        {
            int index = 0;
            foreach (Item item in this.StackDirty)
            {
                if (this.StackSizes.TryGetValue(item, out int stack) && item.Stack != stack)
                    sizesChanged[index++] = new ItemStackSizeChange(item, stack, item.Stack);
            }
        }

        changes = new SnapshotItemListDiff(addedItems, removedItems, sizesChanged);
        return true;
    }

    /// <summary>Release watchers and resources.</summary>
    public void Dispose()
    {
        if (UpdateTuning.FastUpdate)
        {
            foreach (NetInt field in this.ItemsByStackField.Keys)
                field.fieldChangeVisibleEvent -= this.StackChangedHandler;
            this.ItemsByStackField.Clear();
        }

        this.StackSizes.Clear();
        this.Added.Clear();
        this.Removed.Clear();
        this.StackDirty.Clear();
        this.InventoryWatcher.Dispose();
    }


    /*********
    ** Private methods
    *********/
    /// <summary>Handle an inventory slot or replacement change (marks the chest dirty before <see cref="Update"/> merges the watcher lists).</summary>
    private void OnInventoryChanged()
    {
        this.HasPending = true;
        this.OnChanged?.Invoke();
    }

    /// <summary>Handle a stack size change on a tracked item.</summary>
    /// <param name="field">The item's stack net field.</param>
    /// <param name="oldValue">The previous stack size.</param>
    /// <param name="newValue">The new stack size.</param>
    private void OnItemStackChanged(NetInt field, int oldValue, int newValue)
    {
        if (oldValue == newValue)
            return;
        if (this.ItemsByStackField.TryGetValue(field, out Item? item))
        {
            this.StackDirty.Add(item);
            this.HasPending = true;
            this.OnChanged?.Invoke();
        }
    }

    /// <summary>Subscribe to stack size changes for the given item (fast path).</summary>
    /// <param name="item">The item to watch.</param>
    private void Subscribe(Item item)
    {
        NetInt field = item.stack;
        if (this.ItemsByStackField.ContainsKey(field))
            return;
        this.ItemsByStackField[field] = item;
        field.fieldChangeVisibleEvent += this.StackChangedHandler;
    }

    /// <summary>Unsubscribe from stack size changes for the given item (fast path).</summary>
    /// <param name="item">The item to stop watching.</param>
    private void Unsubscribe(Item item)
    {
        NetInt field = item.stack;
        if (this.ItemsByStackField.Remove(field))
            field.fieldChangeVisibleEvent -= this.StackChangedHandler;
    }
}
