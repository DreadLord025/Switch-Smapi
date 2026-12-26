using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using StardewModdingAPI.Events;
using StardewValley;

namespace StardewModdingAPI.Framework;

/// <summary>A snapshot of a tracked item list.</summary>
internal class SnapshotItemListDiff
{
    /*********
    ** Accessors
    *********/
    /// <summary>Whether the item list changed.</summary>
    public bool IsChanged { get; }

    /// <summary>The removed values.</summary>
    public Item[] Removed { get; }

    /// <summary>The added values.</summary>
    public Item[] Added { get; }

    /// <summary>The items whose stack sizes changed.</summary>
    public ItemStackSizeChange[] QuantityChanged { get; }


    /*********
    ** Public methods
    *********/
    /// <summary>Update the snapshot.</summary>
    /// <param name="added">The added values.</param>
    /// <param name="removed">The removed values.</param>
    /// <param name="sizesChanged">The items whose stack sizes changed.</param>
    public SnapshotItemListDiff(Item[] added, Item[] removed, ItemStackSizeChange[] sizesChanged)
    {
        this.Removed = removed;
        this.Added = added;
        this.QuantityChanged = sizesChanged;

        this.IsChanged = removed.Length > 0 || added.Length > 0 || sizesChanged.Length > 0;
    }

    /// <summary>Get a snapshot diff if anything changed in the given data.</summary>
    /// <param name="added">The added item stacks.</param>
    /// <param name="removed">The removed item stacks.</param>
    /// <param name="stackSizes">The items with their previous stack sizes.</param>
    /// <param name="changes">The inventory changes, or <c>null</c> if nothing changed.</param>
    /// <returns>Returns whether anything changed.</returns>
    public static bool TryGetChanges(ISet<Item> added, ISet<Item> removed, IDictionary<Item, int> stackSizes, [NotNullWhen(true)] out SnapshotItemListDiff? changes)
    {
        // fast path: scan for changed stack sizes without allocating; nothing changed means no arrays
        int changedCount = 0;
        foreach (KeyValuePair<Item, int> pair in stackSizes)
        {
            if (pair.Key.Stack != pair.Value)
                changedCount++;
        }

        if (changedCount == 0 && added.Count == 0 && removed.Count == 0)
        {
            changes = null;
            return false;
        }

        Item[] addedItems = added.Count == 0 ? [] : new Item[added.Count];
        if (addedItems.Length > 0)
            added.CopyTo(addedItems, 0);
        Item[] removedItems = removed.Count == 0 ? [] : new Item[removed.Count];
        if (removedItems.Length > 0)
            removed.CopyTo(removedItems, 0);

        ItemStackSizeChange[] sizesChanged = changedCount == 0 ? [] : new ItemStackSizeChange[changedCount];
        if (changedCount > 0)
        {
            int index = 0;
            foreach (KeyValuePair<Item, int> pair in stackSizes)
            {
                if (pair.Key.Stack != pair.Value)
                    sizesChanged[index++] = new ItemStackSizeChange(pair.Key, pair.Value, pair.Key.Stack);
            }
        }

        changes = new SnapshotItemListDiff(added: addedItems, removed: removedItems, sizesChanged: sizesChanged);
        return true;
    }
}
