// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// Modifications Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

// Description: Manager for the PropertyChanged event in the "weak event listener"
//              pattern.  See WeakEventTable.cs for an overview.

using System.Runtime.CompilerServices;
using System.Windows;
using MS.Internal;

namespace System.ComponentModel
{
    /// <summary>
    /// Manager for the INotifyPropertyChanged.PropertyChanged event.
    /// </summary>
    public class PropertyChangedEventManager : WeakEventManager
    {
        #region Constructors

        //
        //  Constructors
        //

        private PropertyChangedEventManager()
        {
        }

        #endregion Constructors

        #region Public Methods

        //
        //  Public Methods
        //

        /// <summary>
        /// Add a listener to the given source's event.
        /// </summary>
        public static void AddListener(INotifyPropertyChanged source, IWeakEventListener listener, string propertyName)
        {
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(listener);

            CurrentManager.PrivateAddListener(source, listener, propertyName);
        }

        /// <summary>
        /// Add a listener that has a weak reference to itself: the list shares it.  <see cref="RemoveListener"/> removes it.
        /// </summary>
        internal static void AddListener(INotifyPropertyChanged source, WeakReference listener, string propertyName)
        {
            CurrentManager.AddListener(source, propertyName, null, null, listener);
        }

        /// <summary>
        /// Remove a listener to the given source's event.
        /// </summary>
        public static void RemoveListener(INotifyPropertyChanged source, IWeakEventListener listener, string propertyName)
        {
            /* for app-compat, allow RemoveListener(null, x) - it's a no-op
            if (source == null)
                throw new ArgumentNullException("source");
            */
            ArgumentNullException.ThrowIfNull(listener);

            CurrentManager.PrivateRemoveListener(source, listener, propertyName);
        }

        /// <summary>
        /// Add a handler for the given source's event.
        /// </summary>
        public static void AddHandler(INotifyPropertyChanged source, EventHandler<PropertyChangedEventArgs> handler, string propertyName)
        {
            ArgumentNullException.ThrowIfNull(handler);

            CurrentManager.PrivateAddHandler(source, handler, propertyName);
        }

        /// <summary>
        /// Remove a handler for the given source's event.
        /// </summary>
        public static void RemoveHandler(INotifyPropertyChanged source, EventHandler<PropertyChangedEventArgs> handler, string propertyName)
        {
            ArgumentNullException.ThrowIfNull(handler);

            CurrentManager.PrivateRemoveHandler(source, handler, propertyName);
        }

        #endregion Public Methods

        #region Protected Methods

        //
        //  Protected Methods
        //

        /// <summary>
        /// Return a new list to hold listeners to the event.
        /// </summary>
        protected override ListenerList NewListenerList()
        {
            return new ListenerList<PropertyChangedEventArgs>();
        }

        /// <summary>
        /// Listen to the given source for the event.
        /// </summary>
        protected override void StartListening(object source)
        {
            INotifyPropertyChanged typedSource = (INotifyPropertyChanged)source;
            typedSource.PropertyChanged += ((PropertyListeners)this[source]).Handler;
        }

        /// <summary>
        /// Stop listening to the given source for the event.
        /// </summary>
        protected override void StopListening(object source)
        {
            INotifyPropertyChanged typedSource = (INotifyPropertyChanged)source;
            StopListening(typedSource, (PropertyListeners)this[source]);
        }

        private static void StopListening(INotifyPropertyChanged source, PropertyListeners properties)
        {
            properties.IsStopped = true;
            source.PropertyChanged -= properties.Handler;
        }

        /// <summary>
        /// Remove dead entries from the data for the given source.   Returns true if
        /// some entries were actually removed.
        /// </summary>
        protected override bool Purge(object source, object data, bool purgeAll)
        {
            bool foundDirt = false;

            if (!purgeAll)
            {
                PropertyListeners properties = (PropertyListeners)data;
                if (source != null)
                {
                    foundDirt = properties.Purge();
                }

                if (source == null || properties.IsEmpty)
                {
                    // if there are no more listeners at all, remove the entry from
                    // the main table, and prepare to stop listening
                    purgeAll = true;
                    if (source != null)     // source may have been GC'd
                    {
                        this.Remove(source);
                    }
                }
            }

            if (purgeAll)
            {
                // stop listening.  List cleanup is handled by Purge()
                if (source != null) // source may have been GC'd
                {
                    StopListening((INotifyPropertyChanged)source, (PropertyListeners)data);
                }
                foundDirt = true;
            }

            return foundDirt;
        }

        #endregion Protected Methods

        #region Private Properties

        //
        //  Private Properties
        //

        // get the event manager for the current thread
        private static PropertyChangedEventManager CurrentManager
        {
            get
            {
                Type managerType = typeof(PropertyChangedEventManager);
                PropertyChangedEventManager manager = (PropertyChangedEventManager)GetCurrentManager(managerType);

                // at first use, create and register a new manager
                if (manager == null)
                {
                    manager = new PropertyChangedEventManager();
                    SetCurrentManager(managerType, manager);
                }

                return manager;
            }
        }

        #endregion Private Properties

        #region Private Methods

        //
        //  Private Methods
        //

        // PropertyChanged is a special case - we superimpose per-property granularity
        // on top of this event, by keeping separate lists of listeners for
        // each property.

        // Add a listener to the named property (empty means "any property")
        private void PrivateAddListener(INotifyPropertyChanged source, IWeakEventListener listener, string propertyName)
        {
            Debug.Assert(listener != null && source != null && propertyName != null,
                "Listener, source, and propertyName of event cannot be null");

            AddListener(source, propertyName, listener, null);
        }

        // Remove a listener to the named property (empty means "any property")
        private void PrivateRemoveListener(INotifyPropertyChanged source, IWeakEventListener listener, string propertyName)
        {
            Debug.Assert(listener != null && source != null && propertyName != null,
                "Listener, source, and propertyName of event cannot be null");

            RemoveListener(source, propertyName, listener, null);
        }

        // Add a handler for the named property (empty means "any property")
        private void PrivateAddHandler(INotifyPropertyChanged source, EventHandler<PropertyChangedEventArgs> handler, string propertyName)
        {
            AddListener(source, propertyName, null, handler);
        }

        // Remove a handler for the named property (empty means "any property")
        private void PrivateRemoveHandler(INotifyPropertyChanged source, EventHandler<PropertyChangedEventArgs> handler, string propertyName)
        {
            RemoveListener(source, propertyName, null, handler);
        }

        private void AddListener(INotifyPropertyChanged source, string propertyName, IWeakEventListener listener, EventHandler<PropertyChangedEventArgs> handler, WeakReference sharedListener = null)
        {
            ArgumentNullException.ThrowIfNull(propertyName);

            using (WriteLock)
            {
                PropertyListeners properties = (PropertyListeners)this[source];

                if (properties == null)
                {
                    // no entry in the table - add a new one
                    properties = new PropertyListeners(this, source);

                    this[source] = properties;

                    // listen for the desired events
                    StartListening(source);
                }

                ListenerList<PropertyChangedEventArgs> list = properties.GetForWriting(propertyName, create: true);

                // add a listener to the list
                if (sharedListener != null)
                {
                    list.Add(sharedListener);
                }
                else if (handler != null)
                {
                    list.AddHandler(handler);
                }
                else
                {
                    list.Add(listener);
                }

                properties.All = null;  // invalidate list of all listeners

                // schedule a cleanup pass
                ScheduleCleanup();
            }
        }

        private void RemoveListener(INotifyPropertyChanged source, string propertyName, IWeakEventListener listener, EventHandler<PropertyChangedEventArgs> handler)
        {
            using (WriteLock)
            {
                PropertyListeners properties = (PropertyListeners)this[source];

                if (properties != null)
                {
                    ArgumentNullException.ThrowIfNull(propertyName);
                    ListenerList<PropertyChangedEventArgs> list = properties.GetForWriting(propertyName, create: false);

                    if (list != null)
                    {
                        // remove a listener from the list
                        if (handler != null)
                        {
                            list.RemoveHandler(handler);
                        }
                        else
                        {
                            list.Remove(listener);
                        }

                        // when the last listener goes away, remove the list
                        if (list.IsEmpty)
                        {
                            properties.Remove(propertyName);
                        }
                    }

                    if (properties.IsEmpty)
                    {
                        StopListening(source);

                        Remove(source);
                    }

                    properties.All = null;  // invalidate list of all listeners
                }
            }
        }

        // event handler for PropertyChanged event
        private void OnPropertyChanged(PropertyListeners properties, object sender, PropertyChangedEventArgs args)
        {
            ListenerList list;
            string propertyName = args.PropertyName;

            // get the list of listeners
            using (ReadLock)
            {
                // WPF NT: the handler knows the listeners of its source, so a change needs no look-up in the table, which
                // with many sources is two or three reads from main memory. A source that raises the event in the name of
                // another object reaches the listeners of that object, as before.
                if (properties.IsStopped || !properties.IsSource(sender))
                {
                    properties = (PropertyListeners)this[sender];
                }

                if (properties == null)
                {
                    // this can happen when the last listener stops listening, but the
                    // source raises the event on another thread after the dictionary
                    // has been removed
                    list = ListenerList.Empty;
                }
                else if (!String.IsNullOrEmpty(propertyName))
                {
                    // source has changed a particular property.  Notify targets
                    // who are listening either for this property or for all properties.
                    ListenerList listeners = properties.Get(propertyName);
                    ListenerList genericListeners = properties.Get(String.Empty);

                    if (genericListeners == null)
                    {
                        // only specific listeners, or no listeners at all
                        list = listeners ?? ListenerList.Empty;
                    }
                    else if (listeners == null)
                    {
                        list = genericListeners;    // only generic listeners
                    }
                    else
                    {
                        // there are both specific and generic listeners -
                        // combine the two lists.
                        list = new ListenerList<PropertyChangedEventArgs>(listeners.Count + genericListeners.Count);
                        Append(list, listeners);
                        Append(list, genericListeners);
                    }
                }
                else
                {
                    // source has changed all properties.  Notify all targets.
                    // Use previously calculated combined list, if available. Writers, which
                    // discard it, are kept out by the lock; two readers make the same list.
                    list = properties.All ??= properties.Combine();
                }

                // mark the list "in use", even outside the read lock,
                // so that any writers will know not to modify it (they'll
                // modify a clone intead).
                list.BeginUse();
            }

            // deliver the event, being sure to undo the effect of BeginUse().
            try
            {
                DeliverEventToList(sender, args, list);
            }
            finally
            {
                list.EndUse();
            }
        }

        private static void Append(ListenerList list, ListenerList listeners)
        {
            foreach (ref readonly Listener listener in listeners.Listeners)
            {
                if (!listener.IsVacant)
                {
                    list.Add(listener);
                }
            }
        }

        #endregion Private Methods

        /// <summary>
        /// The listeners of one source, by property name (without regard to case; empty means "any property").
        /// </summary>
        private sealed class PropertyListeners
        {
            // Most sources are listened to for a few properties: those are searched, more are hashed.
            private const int LinearLimit = 8;

            private KeyValuePair<string, ListenerList<PropertyChangedEventArgs>>[] _few = new KeyValuePair<string, ListenerList<PropertyChangedEventArgs>>[1];
            private int _count;
            private Dictionary<string, ListenerList<PropertyChangedEventArgs>> _many;

            private readonly PropertyChangedEventManager _manager;
            private readonly int _sourceHash;

            public PropertyListeners(PropertyChangedEventManager manager, object source)
            {
                _manager = manager;
                _sourceHash = RuntimeHelpers.GetHashCode(source);
                Handler = OnPropertyChanged;
            }

            /// <summary>What listens to the source. The source refers to these listeners, they don't refer to the source.</summary>
            public PropertyChangedEventHandler Handler { get; }

            /// <summary>True once the manager stopped listening to the source.</summary>
            public bool IsStopped;

            /// <summary>
            /// True if the object is the source. (By its identity hash code: a reference to the source would keep it alive, and
            /// following a weak one costs what the handler saves. Only a source that raises its event in the name of another
            /// object gets here with one that isn't the source, and bindings compare the sender with their items anyway.)
            /// </summary>
            public bool IsSource(object sender) => RuntimeHelpers.GetHashCode(sender) == _sourceHash;

            private void OnPropertyChanged(object sender, PropertyChangedEventArgs args) => _manager.OnPropertyChanged(this, sender, args);

            /// <summary>The listeners of all properties in one list, or null when it was not needed since the last change.</summary>
            public ListenerList<PropertyChangedEventArgs> All;

            public bool IsEmpty => (_many is null ? _count : _many.Count) == 0;

            public ListenerList<PropertyChangedEventArgs> Get(string name)
            {
                if (_many is not null)
                {
                    return _many.GetValueOrDefault(name);
                }

                int i = IndexOf(name);
                return i >= 0 ? _few[i].Value : null;
            }

            /// <summary>The list of a property, a clone of it if events are being delivered to it.</summary>
            public ListenerList<PropertyChangedEventArgs> GetForWriting(string name, bool create)
            {
                ListenerList list = Get(name);
                if (list is null)
                {
                    if (!create)
                    {
                        return null;
                    }

                    list = new ListenerList<PropertyChangedEventArgs>();
                    Set(name, (ListenerList<PropertyChangedEventArgs>)list);
                }
                else if (ListenerList.PrepareForWriting(ref list))
                {
                    Set(name, (ListenerList<PropertyChangedEventArgs>)list);
                }

                return (ListenerList<PropertyChangedEventArgs>)list;
            }

            private void Set(string name, ListenerList<PropertyChangedEventArgs> list)
            {
                if (_many is not null)
                {
                    _many[name] = list;
                    return;
                }

                int i = IndexOf(name);
                if (i < 0)
                {
                    if (_count == LinearLimit)
                    {
                        _many = new Dictionary<string, ListenerList<PropertyChangedEventArgs>>(_few, StringComparer.OrdinalIgnoreCase) { { name, list } };
                        _few = null;
                        return;
                    }

                    if (_count == _few.Length)
                    {
                        Array.Resize(ref _few, _count * 2);
                    }

                    i = _count++;
                }

                _few[i] = new(name, list);
            }

            public void Remove(string name)
            {
                if (_many is not null)
                {
                    _many.Remove(name);
                }
                else
                {
                    RemoveAt(IndexOf(name));
                }
            }

            private void RemoveAt(int i)
            {
                _count--;
                Array.Copy(_few, i + 1, _few, i, _count - i);
                _few[_count] = default;
            }

            private int IndexOf(string name)
            {
                ReadOnlySpan<KeyValuePair<string, ListenerList<PropertyChangedEventArgs>>> few = _few.AsSpan(0, _count);
                for (int i = 0; i < few.Length; i++)
                {
                    if ((object)few[i].Key == (object)name || string.Equals(few[i].Key, name, StringComparison.OrdinalIgnoreCase))
                    {
                        return i;
                    }
                }

                return -1;
            }

            /// <summary>Removes the listeners that were collected. True if there were any.</summary>
            public bool Purge()
            {
                bool foundDirt = false;
                if (_many is null)
                {
                    for (int i = _count - 1; i >= 0; i--)
                    {
                        ListenerList list = _few[i].Value;
                        if (PurgeList(ref list))
                        {
                            foundDirt = true;
                            _few[i] = new(_few[i].Key, (ListenerList<PropertyChangedEventArgs>)list);
                        }

                        if (list.IsEmpty)
                        {
                            RemoveAt(i);
                        }
                    }
                }
                else
                {
                    List<KeyValuePair<string, ListenerList<PropertyChangedEventArgs>>> changed = null;
                    foreach (KeyValuePair<string, ListenerList<PropertyChangedEventArgs>> entry in _many)
                    {
                        ListenerList list = entry.Value;
                        if (PurgeList(ref list))
                        {
                            foundDirt = true;
                            (changed ??= new()).Add(new(entry.Key, (ListenerList<PropertyChangedEventArgs>)list));
                        }
                    }

                    if (changed is not null)
                    {
                        foreach (KeyValuePair<string, ListenerList<PropertyChangedEventArgs>> entry in changed)
                        {
                            if (entry.Value.IsEmpty)
                            {
                                _many.Remove(entry.Key);
                            }
                            else
                            {
                                _many[entry.Key] = entry.Value;
                            }
                        }
                    }
                }

                if (foundDirt)
                {
                    All = null;
                }

                return foundDirt;
            }

            private static bool PurgeList(ref ListenerList list)
            {
                if (!list.HasStaleEntries)
                {
                    return false;
                }

                // (a clone has no stale entries to begin with)
                if (!ListenerList.PrepareForWriting(ref list))
                {
                    list.Purge();
                }

                return true;
            }

            public ListenerList<PropertyChangedEventArgs> Combine()
            {
                var all = new ListenerList<PropertyChangedEventArgs>();
                if (_many is null)
                {
                    for (int i = 0; i < _count; i++)
                    {
                        Append(all, _few[i].Value);
                    }
                }
                else
                {
                    foreach (ListenerList<PropertyChangedEventArgs> list in _many.Values)
                    {
                        Append(all, list);
                    }
                }

                return all;
            }
        }
    }
}

