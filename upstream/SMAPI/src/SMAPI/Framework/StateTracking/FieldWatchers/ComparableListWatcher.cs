using System.Collections.Generic;
using System.Linq;

namespace StardewModdingAPI.Framework.StateTracking.FieldWatchers;

/// <summary>A watcher which detects changes to a collection of values using a specified <see cref="IEqualityComparer{T}"/> instance.</summary>
/// <typeparam name="TValue">The value type within the collection.</typeparam>
internal class ComparableListWatcher<TValue> : BaseDisposableWatcher, ICollectionWatcher<TValue>
{
    /*********
    ** Fields
    *********/
    /// <summary>The collection to watch.</summary>
    private readonly ICollection<TValue> CurrentValues;

    /// <summary>The values during the previous update.</summary>
    private HashSet<TValue> LastValues;

    /// <summary>Reusable buffer set swapped with <see cref="LastValues"/> each update (fast path).</summary>
    private HashSet<TValue> CurrentSet;

    /// <summary>The pairs added since the last reset.</summary>
    private readonly List<TValue> AddedImpl = [];

    /// <summary>The pairs removed since the last reset.</summary>
    private readonly List<TValue> RemovedImpl = [];


    /*********
    ** Accessors
    *********/
    /// <inheritdoc />
    public string Name { get; }

    /// <inheritdoc />
    public bool IsChanged => this.AddedImpl.Count > 0 || this.RemovedImpl.Count > 0;

    /// <inheritdoc />
    public IEnumerable<TValue> Added => this.AddedImpl;

    /// <inheritdoc />
    public IEnumerable<TValue> Removed => this.RemovedImpl;


    /*********
    ** Public methods
    *********/
    /// <summary>Construct an instance.</summary>
    /// <param name="name">A name which identifies what the watcher is watching, used for troubleshooting.</param>
    /// <param name="values">The collection to watch.</param>
    /// <param name="comparer">The equality comparer which indicates whether two values are the same.</param>
    public ComparableListWatcher(string name, ICollection<TValue> values, IEqualityComparer<TValue> comparer)
    {
        this.Name = name;
        this.CurrentValues = values;
        this.LastValues = new HashSet<TValue>(comparer);
        this.CurrentSet = new HashSet<TValue>(comparer);
    }

    /// <inheritdoc />
    public void Update()
    {
        this.AssertNotDisposed();

        // optimize for zero items
        if (this.CurrentValues.Count == 0)
        {
            if (this.LastValues.Count > 0)
            {
                this.RemovedImpl.AddRange(this.LastValues);
                this.LastValues.Clear();
            }
            return;
        }

        if (UpdateTuning.FastUpdate)
        {
            // detect changes by filling a reusable set and swapping it with the baseline (no LINQ/HashSet allocation)
            HashSet<TValue> curValues = this.CurrentSet;
            curValues.Clear();
            foreach (TValue value in this.CurrentValues)
                curValues.Add(value);

            HashSet<TValue> lastValues = this.LastValues;
            foreach (TValue value in lastValues)
            {
                if (!curValues.Contains(value))
                    this.RemovedImpl.Add(value);
            }
            foreach (TValue value in curValues)
            {
                if (!lastValues.Contains(value))
                    this.AddedImpl.Add(value);
            }
            this.LastValues = curValues;
            this.CurrentSet = lastValues;
            return;
        }

        // detect changes
        HashSet<TValue> curValuesLegacy = new HashSet<TValue>(this.CurrentValues, this.LastValues.Comparer);
        this.RemovedImpl.AddRange(from value in this.LastValues where !curValuesLegacy.Contains(value) select value);
        this.AddedImpl.AddRange(from value in curValuesLegacy where !this.LastValues.Contains(value) select value);
        this.LastValues = curValuesLegacy;
    }

    /// <inheritdoc />
    public void Reset()
    {
        this.AssertNotDisposed();

        this.AddedImpl.Clear();
        this.RemovedImpl.Clear();
    }
}
