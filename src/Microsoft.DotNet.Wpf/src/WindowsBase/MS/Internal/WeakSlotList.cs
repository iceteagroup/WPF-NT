// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Runtime.CompilerServices;
using System.Threading;

namespace MS.Internal
{
    /// <summary>An entry of a <see cref="WeakSlotList{T}"/>: it refers weakly to what it stands for.</summary>
    internal interface IWeakSlot<T> where T : struct
    {
        /// <summary>True for default(T), which marks the place of a removed entry.</summary>
        bool IsVacant { get; }

        /// <summary>False once what the entry refers to has been collected.</summary>
        bool IsAlive { get; }

        /// <summary>The identity hash code of what the entry refers to; 0 when it was collected.</summary>
        int IdentityHashCode { get; }

        /// <summary>True if this entry and the given one refer to the same things.</summary>
        bool Matches(in T other);
    }

    /// <summary>
    /// The listeners of an event or the dependents of a property, in the order they registered. Adding and removing one
    /// takes the same time however many there are. WPF searched and shifted an array, so rebinding the elements that
    /// share one source took time proportional to the square of their number.
    /// </summary>
    /// <remarks>
    /// A short list is an array that is searched and shifted. In a longer one a removed entry leaves a vacant slot, and the
    /// slots are found through the identity hash codes of their targets; the array is compacted when half of it is vacant.
    ///
    /// Writers exclude each other and all readers, except for <see cref="Compact"/>, which a reader may cause
    /// (<see cref="Count"/>) while others read: readers take the array and its length with <see cref="Read"/>, and
    /// compacting leaves the array they hold as it was.
    /// </remarks>
    internal struct WeakSlotList<T> where T : struct, IWeakSlot<T>
    {
        // Up to this many slots, searching and shifting costs less than hashing.
        private const int LinearLimit = 32;

        private T[] _slots;
        private int _used;                  // slots in use, the vacant ones included
        private int _vacant;
        private SlotIndex _index;           // null until a removal from a long list needs it

        /// <summary>Makes room for the given number of entries.</summary>
        public WeakSlotList(int capacity)
        {
            _slots = capacity > 0 ? new T[capacity] : null;
        }

        /// <summary>The number of entries. Compacts the list, so that the indexer can take every index below it.</summary>
        public int Count
        {
            get
            {
                if (Volatile.Read(ref _vacant) != 0)
                {
                    Compact();
                }

                return _used;
            }
        }

        public bool IsEmpty => _used == _vacant;

        /// <summary>The entry at the given index, below a <see cref="Count"/> read since the last change.</summary>
        public T this[int index] => _slots[index];

        /// <summary>
        /// The slots as they are now, for reading only: skip those that are vacant. Later changes are made in this array
        /// (a caller that runs foreign code meanwhile copies it, or keeps writers away as ListenerList does).
        /// </summary>
        public ReadOnlySpan<T> Read()
        {
            if (Volatile.Read(ref _vacant) == 0)
            {
                return new ReadOnlySpan<T>(_slots, 0, _used);
            }

            lock (CompactionLock)
            {
                return new ReadOnlySpan<T>(_slots, 0, _used);
            }
        }

        public void Add(in T slot)
        {
            if (_slots is null)
            {
                _slots = new T[1];
            }
            else if (_used == _slots.Length)
            {
                // Entries whose targets are gone make room first.
                if (!RemoveDead() || _slots is null || _used > _slots.Length - _slots.Length / 4)
                {
                    Array.Resize(ref _slots, Math.Max(_used * 2, 2));
                }
            }

            _slots[_used] = slot;
            _index?.Add(_used, slot.IdentityHashCode);
            _used++;
        }

        /// <summary>Removes the last entry (or the first) that matches. False when there is none.</summary>
        public bool Remove(in T slot, bool first = false)
        {
            int found = -1;
            if (_used <= LinearLimit)
            {
                for (int i = first ? 0 : _used - 1; i >= 0 && i < _used; i += first ? 1 : -1)
                {
                    if (!_slots[i].IsVacant && _slots[i].Matches(slot))
                    {
                        found = i;
                        break;
                    }
                }

                if (found < 0)
                {
                    return false;
                }

                _index = null;
                _used--;
                Array.Copy(_slots, found + 1, _slots, found, _used - found);
                _slots[_used] = default;
                return true;
            }

            _index ??= BuildIndex();
            int hash = slot.IdentityHashCode;
            for (int i = _index.Last(hash); i >= 0; i = _index.Previous(i))
            {
                if (_slots[i].Matches(slot))
                {
                    found = i;
                    if (!first)
                    {
                        break;
                    }
                }
            }

            if (found < 0)
            {
                return false;
            }

            _index.Remove(found, hash);
            _slots[found] = default;
            _vacant++;
            while (_used > 0 && _slots[_used - 1].IsVacant)
            {
                _used--;
                _vacant--;
            }

            if (_vacant > _used / 2)
            {
                Compact();
            }

            return true;
        }

        /// <summary>Removes the entries whose targets were collected. True if there were any.</summary>
        public bool RemoveDead()
        {
            bool found = false;
            for (int i = 0; i < _used; i++)
            {
                if (!_slots[i].IsVacant && !_slots[i].IsAlive)
                {
                    _slots[i] = default;
                    _vacant++;
                    found = true;
                }
            }

            if (found)
            {
                Compact();
            }

            return found;
        }

        /// <summary>True if an entry's target was collected.</summary>
        public bool HasDead()
        {
            foreach (ref readonly T slot in Read())
            {
                if (!slot.IsVacant && !slot.IsAlive)
                {
                    return true;
                }
            }

            return false;
        }

        // Rare (a long list half of which was removed, or one read by a custom event manager), so one lock for all lists.
        private static readonly object CompactionLock = new object();

        private void Compact()
        {
            lock (CompactionLock)
            {
                if (_vacant == 0)
                {
                    return;
                }

                // Into a new array: another thread may be reading this one.
                int count = _used - _vacant;
                T[] compacted = count > 0 ? new T[Math.Max(count + count / 4, 4)] : null;
                int n = 0;
                for (int i = 0; i < _used; i++)
                {
                    if (!_slots[i].IsVacant)
                    {
                        compacted[n++] = _slots[i];
                    }
                }

                _index = null;
                _slots = compacted;
                _used = n;
                Volatile.Write(ref _vacant, 0);
            }
        }

        private SlotIndex BuildIndex()
        {
            var index = new SlotIndex(_used);
            for (int i = 0; i < _used; i++)
            {
                if (!_slots[i].IsVacant)
                {
                    index.Add(i, _slots[i].IdentityHashCode);
                }
            }

            return index;
        }

        /// <summary>Identity hash code to the slots that have it, the last one first.</summary>
        private sealed class SlotIndex
        {
            private readonly Dictionary<int, int> _last;
            private int[] _previous;

            public SlotIndex(int capacity)
            {
                _last = new Dictionary<int, int>(capacity);
                _previous = new int[capacity + capacity / 4];
            }

            public int Last(int hash) => _last.TryGetValue(hash, out int slot) ? slot : -1;

            public int Previous(int slot) => _previous[slot];

            public void Add(int slot, int hash)
            {
                if (slot >= _previous.Length)
                {
                    Array.Resize(ref _previous, Math.Max(slot + 1, _previous.Length * 2));
                }

                _previous[slot] = Last(hash);
                _last[hash] = slot;
            }

            public void Remove(int slot, int hash)
            {
                int i = _last[hash];
                if (i == slot)
                {
                    if (_previous[slot] >= 0)
                    {
                        _last[hash] = _previous[slot];
                    }
                    else
                    {
                        _last.Remove(hash);
                    }

                    return;
                }

                while (_previous[i] != slot)
                {
                    i = _previous[i];
                }

                _previous[i] = _previous[slot];
            }
        }
    }
}
