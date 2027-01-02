// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// Modifications Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Buffers;
using System.Runtime.CompilerServices;
using MS.Internal;

namespace System.Windows
{
    //
    // The list of Dependents that depend on a Source[ID]
    //
    // Steps are taken to guard against list corruption due to re-entrancy when
    // the Invalidation callbacks call Add / Remove.   But multi-threaded
    // access is not expected and so locks are not used.
    //
    // WPF NT: in a WeakSlotList, so that an element many bindings read (the window they find by ancestor type) can lose
    // them all without searching the list for each.
    //
    internal sealed class DependentList
    {
        private WeakSlotList<Dependent> _list;

        public void Add(DependencyObject d, DependencyProperty dp, Expression expr)
        {
            // the list cleans itself up when it is full
            _list.Add(new Dependent(d, dp, expr));
        }

        public void Remove(DependencyObject d, DependencyProperty dp, Expression expr)
        {
            _list.Remove(Dependent.ForSearch(d, dp, expr), first: true);
        }

        public bool IsEmpty
        {
            get
            {
                // there are no valid entries.   All callers immediately discard the
                // empty DependentList in this case, so there's no need to clean out
                // the list.  We can just GC collect the WeakReferences.
                ReadOnlySpan<Dependent> dependents = _list.Read();
                for (int i = dependents.Length - 1; i >= 0; i--)
                {
                    if (!dependents[i].IsVacant && dependents[i].IsAlive)
                    {
                        return false;
                    }
                }

                return true;
            }
        }

        public void InvalidateDependents(DependencyObject source, DependencyPropertyChangedEventArgs sourceArgs)
        {
            ReadOnlySpan<Dependent> dependents = _list.Read();
            if (dependents.Length == 1)
            {
                Invalidate(dependents[0], source, sourceArgs);
                return;
            }

            // Take a snapshot of the list to protect against re-entrancy via Add / Remove.
            int count = dependents.Length;
            Dependent[] snapList = ArrayPool<Dependent>.Shared.Rent(count);
            dependents.CopyTo(snapList);
            try
            {
                for (int i = 0; i < count; i++)
                {
                    if (!snapList[i].IsVacant)
                    {
                        Invalidate(snapList[i], source, sourceArgs);
                    }
                }
            }
            finally
            {
                Array.Clear(snapList, 0, count);
                ArrayPool<Dependent>.Shared.Return(snapList);
            }
        }

        // (by value: the list may change while the expression runs)
        private static void Invalidate(Dependent dependent, DependencyObject source, DependencyPropertyChangedEventArgs sourceArgs)
        {
            Expression expression = dependent.Expr;
            if (null != expression)
            {
                expression.OnPropertyInvalidation(source, sourceArgs);

                // Invalidate dependent, unless expression did it already
                if (!expression.ForwardsInvalidations)
                {
                    DependencyObject dependencyObject = dependent.DO;
                    DependencyProperty dependencyProperty = dependent.DP;

                    if (null != dependencyObject && null != dependencyProperty)
                    {
                        // recompute expression
                        dependencyObject.InvalidateProperty(dependencyProperty);
                    }
                }
            }
        }
    }

    /// <summary>The DependentLists of a source, by the GlobalIndex of its properties.</summary>
    internal sealed class DependentListMap
    {
        // Few properties of an element are bound to: they are searched.
        private KeyValuePair<int, DependentList>[] _lists = new KeyValuePair<int, DependentList>[1];
        private int _count;

        public DependentList this[int globalIndex]
        {
            get
            {
                for (int i = 0; i < _count; i++)
                {
                    if (_lists[i].Key == globalIndex)
                    {
                        return _lists[i].Value;
                    }
                }

                return null;
            }
        }

        public void Add(int globalIndex, DependentList list)
        {
            if (_count == _lists.Length)
            {
                Array.Resize(ref _lists, _count * 2);
            }

            _lists[_count++] = new(globalIndex, list);
        }

        public void Remove(int globalIndex)
        {
            for (int i = 0; i < _count; i++)
            {
                if (_lists[i].Key == globalIndex)
                {
                    _lists[i] = _lists[--_count];
                    _lists[_count] = default;
                    return;
                }
            }
        }
    }

    internal readonly struct Dependent : IWeakSlot<Dependent>
    {
        private readonly DependencyProperty _DP;
        private readonly object _wrDO;  // WeakReferences, except in ForSearch
        private readonly object _wrEX;

        public Dependent(DependencyObject o, DependencyProperty p, Expression e)
        {
            _wrEX = e.SelfReference;
            _DP = p;
            _wrDO = (null == o) ? null : e.GetTargetReference(o);
        }

        private Dependent(DependencyProperty p, object o, object e)
        {
            _wrEX = e;
            _DP = p;
            _wrDO = o;
        }

        // A dependent to search a list for, without the cost of weak references; not to be stored.
        public static Dependent ForSearch(DependencyObject o, DependencyProperty p, Expression e) => new Dependent(p, o, (object)e);

        public bool IsVacant => _wrEX is null;

        public bool IsAlive
        {
            get
            {
                if (Expr is null)
                    return false;

                // It is OK to be null but if it isn't, then the target mustn't be dead.
                return _wrDO is null || DO is not null;
            }
        }

        public int IdentityHashCode => RuntimeHelpers.GetHashCode(Expr);

        public DependencyObject DO => (DependencyObject)((_wrDO is WeakReference wr) ? wr.Target : _wrDO);

        public DependencyProperty DP => _DP;

        public Expression Expr => (Expression)((_wrEX is WeakReference wr) ? wr.Target : _wrEX);

        // Dead entries match nothing: the one searched for is alive.
        public bool Matches(in Dependent other) =>
            Expr == other.Expr
            && _DP == other._DP
            && DO == other.DO
            && (_wrDO is null) == (other._wrDO is null);
    }
}
